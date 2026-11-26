using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>
/// "Clean test data" (TM-06): removes what the runs created on an environment, through the
/// application's own API, so the next run starts from a clean state.
///
///  - It works ONLY from records that runs registered (guard 1). It never lists the target's data,
///    so it cannot pick up anything the platform did not create.
///  - TargetAppClient refuses to delete a protected (seeded) offender before any request (guard 2).
///  - Each record is deleted on the URL its run actually used (the run's snapshot), not the
///    environment's current URL, which may have been edited since.
///  - Offenders first, then location points. A point cannot be deleted through the API (no
///    endpoint); deleting its offender should remove it (FR-05) but does not (BUG-10). Each point
///    is looked up in its offender's trail and reported honestly: gone, or still stored.
///  - Records are never deleted from the platform: their status changes (the history of what was
///    created and cleaned stays). Failed and blocked records are tried again on the next clean.
/// </summary>
public class TestDataCleaner(PlatformDbContext db, TargetAppClient target, TimeProvider clock, ILogger<TestDataCleaner> log)
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public async Task<CleanupReportDto> CleanAsync(int environmentId, CancellationToken ct = default)
    {
        var env = await db.Environments.FindAsync([environmentId], ct)
                  ?? throw ApiException.NotFound($"Environment {environmentId} does not exist.");

        var running = await db.Runs.Where(r => r.EnvironmentId == environmentId &&
                                               (r.Status == RunStatus.Queued || r.Status == RunStatus.Running))
            .Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
        if (running is int runId)
            throw ApiException.Conflict($"Run {runId} is executing on '{env.Name}'. Cleaning now would delete data its tests are using; wait or stop it first.");

        if (!await OneAtATime.WaitAsync(0, ct))
            throw ApiException.Conflict("A clean-up is already in progress.");
        try
        {
            var records = await db.TestData.Include(t => t.Run)
                .Where(t => t.Run.EnvironmentId == environmentId &&
                            (t.CleanupStatus == CleanupStatus.Pending || t.CleanupStatus == CleanupStatus.Failed ||
                             t.CleanupStatus == CleanupStatus.Blocked))
                .OrderBy(t => t.Id)
                .ToListAsync(ct);

            foreach (var record in records.Where(r => r.Kind == TestDataKind.Offender))
                await CleanOffenderAsync(record, ct);
            await db.SaveChangesAsync(ct);

            foreach (var group in records.Where(r => r.Kind == TestDataKind.Location)
                         .GroupBy(r => (r.Run.BaseUrl, Parent: r.ParentExternalId ?? "")))
                await CheckLocationsAsync(group.Key.BaseUrl, group.Key.Parent, group.ToList(), ct);
            await db.SaveChangesAsync(ct);

            log.LogInformation("Clean-up on {Env}: {Count} records processed", env.Name, records.Count);
            return Report(env, records);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task CleanOffenderAsync(TestDataRecord record, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (target.IsProtected(record.ExternalId))
        {
            // Never reached in normal use (runs only register what they created), but if it is,
            // the record is blocked here and the client would refuse anyway.
            Set(record, CleanupStatus.Blocked, null, "Seeded test data: protected, never deleted.");
            return;
        }
        try
        {
            var outcome = await target.DeleteOffenderAsync(record.Run.BaseUrl, record.ExternalId, ct);
            if (outcome == DeleteOutcome.Deleted)
                Set(record, CleanupStatus.Deleted, now, "Deleted through the application's API (204).");
            else
                Set(record, CleanupStatus.AlreadyGone, now, "Already deleted, usually by the test's own clean-up (404).");
        }
        catch (ProtectedDataException e)
        {
            Set(record, CleanupStatus.Blocked, null, e.Message);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            Set(record, CleanupStatus.Failed, null, $"Could not delete: {e.Message}");
        }
    }

    private async Task CheckLocationsAsync(string baseUrl, string parent, List<TestDataRecord> points, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (target.IsProtected(parent))
        {
            foreach (var p in points)
                Set(p, CleanupStatus.Blocked, null, $"Belongs to seeded offender {parent}: protected, never deleted.");
            return;
        }

        IReadOnlyList<string> trail;
        try
        {
            trail = await target.GetTrailTimestampsAsync(baseUrl, parent, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            foreach (var p in points) Set(p, CleanupStatus.Failed, null, $"Could not read the trail: {e.Message}");
            return;
        }

        foreach (var point in points)
        {
            var at = point.ExternalId.Contains('@') ? point.ExternalId[(point.ExternalId.IndexOf('@') + 1)..] : null;
            var stillStored = at is null ? trail.Count > 0 : trail.Any(t => SameInstant(t, at));
            if (stillStored)
                Set(point, CleanupStatus.Blocked, null,
                    "Still stored: the API has no endpoint to delete a location point, and deleting its offender " +
                    "does not remove its points (BUG-10, FR-05). Removed automatically once BUG-10 is fixed.");
            else
                Set(point, CleanupStatus.AlreadyGone, now, "No longer in its offender's trail.");
        }
    }

    private static bool SameInstant(string a, string b) =>
        DateTimeOffset.TryParse(a, out var x) && DateTimeOffset.TryParse(b, out var y) ? x == y : a == b;

    private static void Set(TestDataRecord r, CleanupStatus status, DateTime? cleanedAt, string note)
    {
        r.CleanupStatus = status;
        r.CleanedAt = cleanedAt;
        r.CleanupNote = note;
    }

    private static CleanupReportDto Report(TestEnvironment env, List<TestDataRecord> records) => new(
        env.Id, env.Name, records.Count,
        records.Count(r => r.CleanupStatus == CleanupStatus.Deleted),
        records.Count(r => r.CleanupStatus == CleanupStatus.AlreadyGone),
        records.Count(r => r.CleanupStatus == CleanupStatus.Blocked),
        records.Count(r => r.CleanupStatus == CleanupStatus.Failed));
}
