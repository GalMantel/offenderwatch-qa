using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Controllers;

/// <summary>Evidence files of a scenario result (TM-08).</summary>
[ApiController]
[Produces("application/json")]
public class EvidenceController(EvidenceStore store, PlatformDbContext db, IRunEvents events) : ControllerBase
{
    /// <summary>
    /// Attach one evidence file to a result (multipart form: kind + file).
    /// Accepted while the result's run is executing; files are never overwritten.
    /// </summary>
    [HttpPost("api/results/{resultId:int}/evidence")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(EvidenceStore.MaxBytes + 1024 * 1024)]
    [ProducesResponseType<EvidenceDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<EvidenceDto>> Upload(int resultId, [FromForm] EvidenceKind kind, IFormFile file)
    {
        await using var stream = file.OpenReadStream();
        var evidence = await store.SaveAsync(resultId, kind, file.ContentType, stream);

        // A runner reports "finished" first and uploads its evidence afterwards. Re-announce the
        // result, so a page that is watching the run shows the new evidence without a reload.
        var result = await db.TestResults.AsNoTracking().Include(r => r.TestCase).Include(r => r.Evidence)
            .SingleAsync(r => r.Id == resultId);
        await events.ResultChangedAsync(ResultDto.From(result));

        var dto = EvidenceDto.From(evidence);
        return Created(dto.Url, dto);
    }

    /// <summary>
    /// Download an evidence file. Header X-Evidence-Integrity is "verified" when the file still
    /// matches the SHA-256 recorded at upload, and "MODIFIED" when it does not.
    /// </summary>
    [HttpGet("api/evidence/{id:int}")]
    [Produces("application/octet-stream")]
    public async Task<IActionResult> Download(int id)
    {
        var (evidence, bytes, intact) = await store.ReadAsync(id);
        Response.Headers["X-Evidence-Integrity"] = intact ? "verified" : "MODIFIED";
        Response.Headers["X-Evidence-Sha256"] = evidence.Sha256;
        // Evidence never changes, so the browser may cache it for good.
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(bytes, evidence.ContentType);
    }
}
