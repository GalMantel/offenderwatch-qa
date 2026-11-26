using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Controllers;

/// <summary>
/// TM-06: data that scenarios create on the target environment, attributed to the run
/// (and scenario) that created it. Registered the moment it is created, not at clean-up,
/// so data from a stopped or crashed run is still known and can be cleaned.
/// </summary>
[ApiController]
[Produces("application/json")]
public class TestDataController(PlatformDbContext db, TimeProvider clock, TestDataCleaner cleaner) : ControllerBase
{
    /// <summary>
    /// "Clean test data": delete what runs created on an environment, through the application's
    /// own API. Seeded offenders (1–11) are never touched. Refused (409) while a run executes there.
    /// </summary>
    [HttpPost("api/test-data/clean")]
    [ProducesResponseType<CleanupReportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<CleanupReportDto> Clean(CleanRequest request, CancellationToken ct) =>
        cleaner.CleanAsync(request.EnvironmentId!.Value, ct);

    /// <summary>Register one record a scenario created. Registering the same record twice is harmless.</summary>
    [HttpPost("api/runs/{runId:int}/test-data")]
    [ProducesResponseType<TestDataDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<TestDataDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TestDataDto>> Register(int runId, RegisterTestDataRequest request)
    {
        var run = await db.Runs.FindAsync(runId) ?? throw ApiException.NotFound($"Run {runId} does not exist.");
        if (RunReporter.IsFinal(run.Status))
            throw ApiException.Conflict($"Run {runId} is {run.Status}; it can no longer register data.");

        var kind = request.Kind!.Value;
        var existing = await Project(db.TestData.Where(t =>
            t.RunId == runId && t.Kind == kind && t.ExternalId == request.ExternalId)).SingleOrDefaultAsync();
        if (existing is not null) return Ok(existing);

        int? testCaseId = null;
        if (!string.IsNullOrEmpty(request.ScenarioExternalId))
        {
            testCaseId = await db.TestCases.Where(t => t.ExternalId == request.ScenarioExternalId)
                .Select(t => (int?)t.Id).SingleOrDefaultAsync()
                ?? throw ApiException.NotFound($"Scenario '{request.ScenarioExternalId}' is unknown.");
        }

        var record = new TestDataRecord
        {
            RunId = runId,
            TestCaseId = testCaseId,
            Kind = kind,
            ExternalId = request.ExternalId,
            ParentExternalId = request.ParentExternalId,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
            CleanupStatus = CleanupStatus.Pending,
        };
        db.TestData.Add(record);
        await db.SaveChangesAsync();

        var dto = await Project(db.TestData.Where(t => t.Id == record.Id)).SingleAsync();
        return Created($"/api/test-data?runId={runId}", dto);
    }

    /// <summary>Accumulated test data, newest first. Filter by environment, run or clean-up status.</summary>
    [HttpGet("api/test-data")]
    public async Task<IEnumerable<TestDataDto>> List(
        int? environmentId = null, int? runId = null, CleanupStatus? status = null, int limit = 500)
    {
        var query = db.TestData
            .Where(t => environmentId == null || t.Run.EnvironmentId == environmentId)
            .Where(t => runId == null || t.RunId == runId)
            .Where(t => status == null || t.CleanupStatus == status)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .Take(Math.Clamp(limit, 1, 5000));
        return await Project(query).ToListAsync();
    }

    /// <summary>Filter on the entity first, then project: EF cannot translate filters on a DTO.</summary>
    private static IQueryable<TestDataDto> Project(IQueryable<TestDataRecord> records) =>
        records.AsNoTracking().Select(t => new TestDataDto(
            t.Id, t.RunId, t.Run.EnvironmentId, t.Run.EnvironmentName, t.Run.BaseUrl,
            t.TestCaseId, t.TestCase == null ? null : t.TestCase.Name,
            t.Kind, t.ExternalId, t.ParentExternalId,
            t.CreatedAt, t.CleanupStatus, t.CleanedAt, t.CleanupNote));
}
