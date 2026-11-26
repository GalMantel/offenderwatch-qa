using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>
/// Evidence files (TM-08) live on disk under artifacts/{runId}/{resultId}/, with their metadata
/// and SHA-256 in SQLite. Files are written once (never overwritten), set read-only, and their
/// hash is checked again on every read, so a changed file is detected, not served silently.
/// </summary>
public class EvidenceStore(PlatformDbContext db, IConfiguration config, IWebHostEnvironment host, TimeProvider clock)
{
    public const long MaxBytes = 20 * 1024 * 1024;

    // The extension comes from the content type, never from the uploaded file name.
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["text/plain"] = ".txt",
        ["application/json"] = ".json",
    };

    public string Root
    {
        get
        {
            var path = config["Storage:ArtifactsPath"] ?? "artifacts";
            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(host.ContentRootPath, path));
        }
    }

    public async Task<Evidence> SaveAsync(int resultId, EvidenceKind kind, string contentType, Stream content)
    {
        var mediaType = contentType.Split(';')[0].Trim();
        if (!Allowed.TryGetValue(mediaType, out var extension))
            throw ApiException.BadRequest($"Content type '{mediaType}' is not accepted. Allowed: {string.Join(", ", Allowed.Keys)}.");

        var result = await db.TestResults.Include(r => r.Run).SingleOrDefaultAsync(r => r.Id == resultId)
                     ?? throw ApiException.NotFound($"Result {resultId} does not exist.");
        // Evidence belongs to a run while it executes. Once the run is over, its record is closed.
        if (RunReporter.IsFinal(result.Run.Status))
            throw ApiException.Conflict($"Run {result.RunId} is {result.Run.Status}; its evidence is closed.");

        var relative = Path.Combine(result.RunId.ToString(), result.Id.ToString(),
            $"{kind.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}{extension}");
        var fullPath = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        long size;
        string sha256;
        await using (var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write))
        using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var buffer = new byte[81920];
            size = 0;
            int read;
            while ((read = await content.ReadAsync(buffer)) > 0)
            {
                size += read;
                if (size > MaxBytes)
                {
                    file.Close();
                    File.Delete(fullPath);
                    throw ApiException.BadRequest($"Evidence file is larger than {MaxBytes / 1024 / 1024} MB.");
                }
                hasher.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read));
            }
            sha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
        }
        File.SetAttributes(fullPath, FileAttributes.ReadOnly);

        var evidence = new Evidence
        {
            TestResultId = result.Id,
            Kind = kind,
            RelativePath = relative.Replace('\\', '/'),
            ContentType = mediaType,
            SizeBytes = size,
            Sha256 = sha256,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.EvidenceFiles.Add(evidence);
        await db.SaveChangesAsync();
        return evidence;
    }

    /// <summary>Opens a stored file and reports whether it still matches its recorded hash.</summary>
    public async Task<(Evidence Evidence, byte[] Bytes, bool Intact)> ReadAsync(int evidenceId)
    {
        var evidence = await db.EvidenceFiles.AsNoTracking().SingleOrDefaultAsync(e => e.Id == evidenceId)
                       ?? throw ApiException.NotFound($"Evidence {evidenceId} does not exist.");

        var fullPath = Path.GetFullPath(Path.Combine(Root, evidence.RelativePath));
        if (!fullPath.StartsWith(Root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            throw ApiException.NotFound($"The file of evidence {evidenceId} is missing from the artifacts folder.");

        var bytes = await File.ReadAllBytesAsync(fullPath);
        var intact = Convert.ToHexStringLower(SHA256.HashData(bytes)) == evidence.Sha256;
        return (evidence, bytes, intact);
    }
}
