using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace TestPlatform.Api.Services;

public class CleanupOptions
{
    /// <summary>
    /// Offender ids the platform must never delete: the seeded test data (1–11). Set in
    /// appsettings.json (Cleanup:ProtectedOffenderIds). No default in code, because configuration
    /// binding appends to an initialized array instead of replacing it.
    /// </summary>
    public int[] ProtectedOffenderIds { get; set; } = [];
}

/// <summary>Raised instead of sending a request that would delete protected (seeded) data.</summary>
public class ProtectedDataException(string message) : InvalidOperationException(message);

public enum DeleteOutcome { Deleted, NotFound }

/// <summary>
/// The platform's only way to change the application under test (TM-06), through its own API.
/// GUARD 2 of 2: it refuses to delete a protected offender BEFORE any request is sent, whoever
/// the caller is. (Guard 1: the clean-up only ever works from records that runs registered as
/// created by them; it never lists or scans the target's data.)
/// </summary>
public class TargetAppClient(HttpClient http, IOptions<CleanupOptions> options)
{
    public bool IsProtected(string offenderId) =>
        int.TryParse(offenderId, out var id) && options.Value.ProtectedOffenderIds.Contains(id);

    public async Task<DeleteOutcome> DeleteOffenderAsync(string baseUrl, string offenderId, CancellationToken ct = default)
    {
        if (!int.TryParse(offenderId, out var id) || id <= 0)
            throw new ArgumentException($"'{offenderId}' is not an offender id.");
        if (options.Value.ProtectedOffenderIds.Contains(id))
            throw new ProtectedDataException($"Offender {id} is seeded test data and is never deleted.");

        using var response = await http.DeleteAsync($"{baseUrl.TrimEnd('/')}/api/offenders/{id}", ct);
        return response.StatusCode switch
        {
            HttpStatusCode.NoContent or HttpStatusCode.OK => DeleteOutcome.Deleted,
            HttpStatusCode.NotFound => DeleteOutcome.NotFound,
            _ => throw new HttpRequestException(
                $"DELETE offender {id} answered {(int)response.StatusCode}: {await Body(response, ct)}"),
        };
    }

    /// <summary>Timestamps of an offender's trail points (the trail outlives its offender: BUG-10).</summary>
    public async Task<IReadOnlyList<string>> GetTrailTimestampsAsync(string baseUrl, string offenderId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"{baseUrl.TrimEnd('/')}/api/offenders/{Uri.EscapeDataString(offenderId)}/trail", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return [];
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GET trail of offender {offenderId} answered {(int)response.StatusCode}: {await Body(response, ct)}");
        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text)) return [];
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.ValueKind != JsonValueKind.Array
            ? []
            : doc.RootElement.EnumerateArray()
                .Where(p => p.TryGetProperty("timestamp", out _))
                .Select(p => p.GetProperty("timestamp").GetString() ?? "")
                .ToList();
    }

    private static async Task<string> Body(HttpResponseMessage r, CancellationToken ct)
    {
        var body = await r.Content.ReadAsStringAsync(ct);
        return body.Length > 300 ? body[..300] : body;
    }
}
