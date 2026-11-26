using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Tests;

/// <summary>
/// TM-06: "Clean test data" never deletes the seeded offenders (1–11), and cleans what runs left.
/// The fake application records every request, so "never deleted" means "no request was sent".
/// </summary>
public class SeedDataGuardTests : IDisposable
{
    private static readonly int[] Seeded = Enumerable.Range(1, 11).ToArray();
    private const string Gal = "https://app.test/AQApplication/Gal";
    private readonly TestDb testDb = new();
    private readonly FakeApp app = new();

    public void Dispose() => testDb.Dispose();

    // ---- Guard 2: the client itself, whoever calls it ------------------------------------

    [Theory]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("11")]
    public async Task Client_refuses_a_seeded_offender_without_sending_any_request(string id)
    {
        var client = app.Client(Seeded);
        await Assert.ThrowsAsync<ProtectedDataException>(() => client.DeleteOffenderAsync(Gal, id));
        Assert.Empty(app.Requests);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("3; DROP")]
    [InlineData("../offenders/3")]
    public async Task Client_refuses_anything_that_is_not_an_offender_id(string id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => app.Client(Seeded).DeleteOffenderAsync(Gal, id));
        Assert.Empty(app.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, DeleteOutcome.Deleted)]
    [InlineData(HttpStatusCode.NotFound, DeleteOutcome.NotFound)]
    public async Task Client_deletes_a_created_offender_through_the_api(HttpStatusCode status, DeleteOutcome expected)
    {
        app.Answer = (_, _) => (status, "");
        Assert.Equal(expected, await app.Client(Seeded).DeleteOffenderAsync(Gal + "/", "612"));
        Assert.Equal([(HttpMethod.Delete, "/AQApplication/Gal/api/offenders/612")], app.Requests);
    }

    [Fact]
    public async Task Client_reports_an_unexpected_answer_instead_of_guessing()
    {
        app.Answer = (_, _) => (HttpStatusCode.InternalServerError, "boom");
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => app.Client(Seeded).DeleteOffenderAsync(Gal, "612"));
        Assert.Contains("500", e.Message);
    }

    // ---- The whole clean-up ---------------------------------------------------------------

    private TestDataCleaner Cleaner(PlatformDbContext db) =>
        new(db, app.Client(Seeded), TimeProvider.System, NullLogger<TestDataCleaner>.Instance);

    private void Register(int runId, TestDataKind kind, string externalId, string? parent = null)
    {
        using var db = testDb.NewContext();
        db.TestData.Add(new TestDataRecord
        {
            RunId = runId, Kind = kind, ExternalId = externalId, ParentExternalId = parent,
            CreatedAt = DateTime.UtcNow, CleanupStatus = CleanupStatus.Pending,
        });
        db.SaveChanges();
    }

    private TestDataRecord Record(string externalId)
    {
        using var db = testDb.NewContext();
        return db.TestData.AsNoTracking().Single(t => t.ExternalId == externalId);
    }

    [Fact]
    public async Task Clean_up_blocks_seeded_records_and_never_contacts_the_app_about_them()
    {
        var (envId, runId) = testDb.SeedRun(Gal);
        Register(runId, TestDataKind.Offender, "3");                                          // a seeded offender
        Register(runId, TestDataKind.Location, "1@2026-11-26T10:00:00+00:00", parent: "1");   // a point of one

        using var db = testDb.NewContext();
        var report = await Cleaner(db).CleanAsync(envId);

        Assert.Equal(2, report.Blocked);
        Assert.Contains("protected", Record("3").CleanupNote);
        Assert.Contains("seeded", Record("1@2026-11-26T10:00:00+00:00").CleanupNote);
        Assert.Empty(app.Requests); // not a DELETE, not even a trail read
    }

    [Fact]
    public async Task Clean_up_deletes_leftovers_reports_already_gone_and_keeps_the_records()
    {
        var (envId, runId) = testDb.SeedRun(Gal);
        Register(runId, TestDataKind.Offender, "700"); // left behind by a stopped run
        Register(runId, TestDataKind.Offender, "701"); // already deleted by the test's own fixture
        app.Answer = (method, path) => path.EndsWith("/701") ? (HttpStatusCode.NotFound, "") : (HttpStatusCode.NoContent, "");

        using var db = testDb.NewContext();
        var report = await Cleaner(db).CleanAsync(envId);

        Assert.Equal((1, 1), (report.Deleted, report.AlreadyGone));
        Assert.Equal(CleanupStatus.Deleted, Record("700").CleanupStatus);
        Assert.Equal(CleanupStatus.AlreadyGone, Record("701").CleanupStatus);
        using var check = testDb.NewContext();
        Assert.Equal(2, check.TestData.Count()); // history kept: only the status changed
    }

    [Fact]
    public async Task Clean_up_never_touches_data_it_did_not_register()
    {
        // Guard 1: the clean-up starts from the platform's records only. With nothing registered
        // it sends nothing at all, so it cannot reach any other data on the application.
        var (envId, _) = testDb.SeedRun(Gal);
        using var db = testDb.NewContext();
        var report = await Cleaner(db).CleanAsync(envId);
        Assert.Equal(0, report.Processed);
        Assert.Empty(app.Requests);
    }

    [Fact]
    public async Task Location_points_kept_by_bug_10_are_reported_as_still_stored()
    {
        var (envId, runId) = testDb.SeedRun(Gal);
        Register(runId, TestDataKind.Location, "640@2026-11-26T10:00:00.123456+00:00", parent: "640");
        Register(runId, TestDataKind.Location, "640@2026-11-26T11:00:00+00:00", parent: "640");
        // The offender is gone, but its trail still holds the first point (BUG-10).
        app.Answer = (_, path) => path.EndsWith("/trail")
            ? (HttpStatusCode.OK, """[{"id":1,"timestamp":"2026-11-26T10:00:00.123456+00:00"}]""")
            : (HttpStatusCode.NoContent, "");

        using var db = testDb.NewContext();
        await Cleaner(db).CleanAsync(envId);

        var kept = Record("640@2026-11-26T10:00:00.123456+00:00");
        Assert.Equal(CleanupStatus.Blocked, kept.CleanupStatus);
        Assert.Contains("BUG-10", kept.CleanupNote);
        Assert.Equal(CleanupStatus.AlreadyGone, Record("640@2026-11-26T11:00:00+00:00").CleanupStatus);
        Assert.DoesNotContain(app.Requests, r => r.Method == HttpMethod.Delete); // a point is never "deleted"
    }

    [Fact]
    public async Task Clean_up_uses_the_url_the_run_actually_tested()
    {
        var (envId, runId) = testDb.SeedRun("https://old-host.test/App");
        Register(runId, TestDataKind.Offender, "702");
        using (var db = testDb.NewContext())
        {
            db.Environments.Single().BaseUrl = "https://new-host.test/App"; // the environment was edited later
            db.SaveChanges();
        }

        using var ctx = testDb.NewContext();
        await Cleaner(ctx).CleanAsync(envId);
        Assert.Equal([(HttpMethod.Delete, "/App/api/offenders/702")], app.Requests);
    }

    [Fact]
    public async Task Clean_up_is_refused_while_a_run_executes_on_the_environment()
    {
        var (envId, runId) = testDb.SeedRun(Gal, RunStatus.Running);
        Register(runId, TestDataKind.Offender, "703");
        using var db = testDb.NewContext();
        var e = await Assert.ThrowsAsync<ApiException>(() => Cleaner(db).CleanAsync(envId));
        Assert.Equal(409, e.StatusCode);
        Assert.Empty(app.Requests);
    }

    [Fact]
    public async Task A_failed_delete_is_recorded_and_retried_next_time()
    {
        var (envId, runId) = testDb.SeedRun(Gal);
        Register(runId, TestDataKind.Offender, "704");
        app.Answer = (_, _) => (HttpStatusCode.ServiceUnavailable, "down");
        using (var db = testDb.NewContext())
            Assert.Equal(1, (await Cleaner(db).CleanAsync(envId)).Failed);

        app.Answer = (_, _) => (HttpStatusCode.NoContent, "");
        using (var db = testDb.NewContext())
            Assert.Equal(1, (await Cleaner(db).CleanAsync(envId)).Deleted);
    }
}
