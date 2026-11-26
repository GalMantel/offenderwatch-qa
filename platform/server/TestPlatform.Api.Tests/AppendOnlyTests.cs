using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Tests;

/// <summary>TM-05: history is append-only; TM-02: how totals keep expected failures apart.</summary>
public class AppendOnlyTests : IDisposable
{
    private readonly TestDb testDb = new();
    public void Dispose() => testDb.Dispose();

    private int SeedResult(ResultStatus status)
    {
        var (_, runId) = testDb.SeedRun();
        using var db = testDb.NewContext();
        var testCase = new TestCase { ExternalId = $"x::t{Guid.NewGuid():N}", Name = "t", FirstSeenAt = DateTime.UtcNow };
        var result = new TestResult { RunId = runId, TestCase = testCase, Status = status, Outcome = status == ResultStatus.Finished ? ResultOutcome.Passed : null };
        db.TestResults.Add(result);
        db.SaveChanges();
        return result.Id;
    }

    [Fact]
    public void A_run_cannot_be_deleted()
    {
        var (_, runId) = testDb.SeedRun();
        using var db = testDb.NewContext();
        db.Runs.Remove(db.Runs.Find(runId)!);
        Assert.Throws<AppendOnlyViolationException>(() => db.SaveChanges());
    }

    [Fact]
    public void A_finished_result_cannot_be_rewritten()
    {
        var id = SeedResult(ResultStatus.Finished);
        using var db = testDb.NewContext();
        db.TestResults.Find(id)!.Outcome = ResultOutcome.Failed;
        Assert.Throws<AppendOnlyViolationException>(() => db.SaveChanges());
    }

    [Fact]
    public void A_result_may_still_progress_while_its_run_executes()
    {
        var id = SeedResult(ResultStatus.Running);
        using var db = testDb.NewContext();
        var r = db.TestResults.Find(id)!;
        r.Status = ResultStatus.Finished;
        r.Outcome = ResultOutcome.Passed;
        db.SaveChanges(); // allowed: Running -> Finished
        using var check = testDb.NewContext();
        Assert.Equal(ResultStatus.Finished, check.TestResults.AsNoTracking().Single(x => x.Id == id).Status);
    }

    [Fact]
    public void Stored_evidence_cannot_be_changed_or_deleted()
    {
        var resultId = SeedResult(ResultStatus.Finished);
        int evidenceId;
        using (var db = testDb.NewContext())
        {
            var e = new Evidence { TestResultId = resultId, Kind = EvidenceKind.Log, RelativePath = "1/1/log.txt", ContentType = "text/plain", Sha256 = new string('a', 64), CreatedAt = DateTime.UtcNow };
            db.EvidenceFiles.Add(e);
            db.SaveChanges();
            evidenceId = e.Id;
        }
        using (var db = testDb.NewContext())
        {
            db.EvidenceFiles.Find(evidenceId)!.Sha256 = new string('b', 64);
            Assert.Throws<AppendOnlyViolationException>(() => db.SaveChanges());
        }
        using (var db = testDb.NewContext())
        {
            db.EvidenceFiles.Remove(db.EvidenceFiles.Find(evidenceId)!);
            Assert.Throws<AppendOnlyViolationException>(() => db.SaveChanges());
        }
    }

    [Fact]
    public void The_database_itself_refuses_to_delete_an_environment_that_has_runs()
    {
        var (envId, _) = testDb.SeedRun();
        using var db = testDb.NewContext();
        // Bypass the C# guard entirely: the foreign key (RESTRICT) still protects the history.
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            db.Database.ExecuteSqlRaw("DELETE FROM Environments WHERE Id = {0}", envId));
    }

    [Fact]
    public void Totals_keep_known_bugs_apart_and_count_an_unexpected_pass_as_a_failure()
    {
        var totals = RunReporter.Count([
            (ResultStatus.Finished, ResultOutcome.Passed),
            (ResultStatus.Finished, ResultOutcome.Failed),
            (ResultStatus.Finished, ResultOutcome.Error),
            (ResultStatus.Finished, ResultOutcome.UnexpectedPass),
            (ResultStatus.Finished, ResultOutcome.ExpectedFail),
            (ResultStatus.Finished, ResultOutcome.Skipped),
            (ResultStatus.Finished, ResultOutcome.NotRun),
            (ResultStatus.Running, null),
        ]);
        Assert.Equal(new Contracts.RunTotals(Total: 8, Passed: 1, Failed: 3, ExpectedFailed: 1, Skipped: 1, NotRun: 1, Pending: 1), totals);
    }
}
