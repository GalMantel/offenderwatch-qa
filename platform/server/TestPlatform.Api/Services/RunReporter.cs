using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>
/// The run lifecycle (TM-02) as a small state machine. Every runner event goes through here:
///   run:      Queued → Running → Completed | Stopped | Aborted
///   scenario: Queued → Running → Finished (frozen; TM-05)
/// Each change is saved first and then announced through <see cref="IRunEvents"/>.
/// </summary>
public class RunReporter(PlatformDbContext db, IRunEvents events, TimeProvider clock)
{
    public static bool IsFinal(RunStatus s) => s is RunStatus.Completed or RunStatus.Stopped or RunStatus.Aborted;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<RunSummaryDto> CreateRunAsync(CreateRunRequest request)
    {
        var env = request.EnvironmentId is int id
            ? await db.Environments.FindAsync(id) ?? throw ApiException.NotFound($"Environment {id} does not exist.")
            : await db.Environments.SingleOrDefaultAsync(e => e.IsDefault)
              ?? throw ApiException.BadRequest("No environment given and no default environment is set.");
        if (env.IsArchived) throw ApiException.Conflict($"Environment '{env.Name}' is archived.");

        var run = new Run
        {
            EnvironmentId = env.Id,
            EnvironmentName = env.Name, // snapshot: what this run actually tested (TM-01)
            BaseUrl = env.BaseUrl,
            Status = RunStatus.Queued,
            Trigger = request.Trigger,
            Runner = request.Runner,
            CreatedAt = Now,
        };
        db.Runs.Add(run);
        await db.SaveChangesAsync();
        return await PublishRunAsync(run);
    }

    public async Task<RunSummaryDto> StartRunAsync(int runId, StartRunRequest request)
    {
        var run = await GetRunAsync(runId);
        if (run.Status != RunStatus.Queued)
            throw ApiException.Conflict($"Run {runId} is {run.Status}; only a queued run can start.");
        run.CodeVersion = request.CodeVersion;
        await MarkRunningAsync(run, request.Runner);
        return await PublishRunAsync(run);
    }

    /// <summary>The runner's collected scenarios. Each becomes a Queued result.</summary>
    public async Task<IReadOnlyList<ResultDto>> ScenariosCollectedAsync(int runId, ScenariosCollectedRequest request)
    {
        var run = await GetOpenRunAsync(runId);
        var created = new List<TestResult>();
        foreach (var info in request.Scenarios.DistinctBy(s => s.ExternalId))
        {
            var testCase = await UpsertTestCaseAsync(info);
            var exists = testCase.Id != 0 &&
                         await db.TestResults.AnyAsync(r => r.RunId == run.Id && r.TestCaseId == testCase.Id);
            if (exists) continue;

            var result = new TestResult { Run = run, TestCase = testCase, Status = ResultStatus.Queued };
            db.TestResults.Add(result);
            created.Add(result);
        }
        await db.SaveChangesAsync();

        var dtos = created.Select(ResultDto.From).ToList();
        foreach (var dto in dtos) await events.ResultChangedAsync(dto);
        await PublishRunAsync(run);
        return dtos;
    }

    public async Task<ResultDto> ScenarioStartedAsync(int runId, ScenarioStartedRequest request)
    {
        var run = await GetOpenRunAsync(runId);
        if (run.Status == RunStatus.Queued) await MarkRunningAsync(run, runner: null);

        var result = await FindOrCreateResultAsync(run, request.ExternalId, request.Scenario);
        if (result.Status == ResultStatus.Finished)
            throw ApiException.Conflict($"Scenario '{request.ExternalId}' already finished in run {runId}.");

        result.Status = ResultStatus.Running;
        result.StartedAt = Now;
        await db.SaveChangesAsync();
        return await PublishResultAsync(result);
    }

    public async Task<ResultDto> ScenarioFinishedAsync(int runId, ScenarioFinishedRequest request)
    {
        var outcome = request.Outcome!.Value;
        if (outcome == ResultOutcome.NotRun)
            throw ApiException.BadRequest("NotRun is set by the platform when a run ends early, not by a runner.");

        var run = await GetOpenRunAsync(runId);
        if (run.Status == RunStatus.Queued) await MarkRunningAsync(run, runner: null);

        var result = await FindOrCreateResultAsync(run, request.ExternalId, request.Scenario);
        if (result.Status == ResultStatus.Finished)
            throw ApiException.Conflict($"Scenario '{request.ExternalId}' already finished in run {runId}.");

        var now = Now;
        result.Status = ResultStatus.Finished;
        result.Outcome = outcome;
        result.StartedAt ??= now;
        result.FinishedAt = now;
        result.DurationMs = request.DurationMs ?? (now - result.StartedAt.Value).TotalMilliseconds;
        result.BugRef = request.BugRef;
        result.FailureMessage = request.FailureMessage;
        result.StackTrace = request.StackTrace;
        await db.SaveChangesAsync();

        var dto = await PublishResultAsync(result);
        await PublishRunAsync(run);
        return dto;
    }

    /// <summary>
    /// Ends a run. Scenarios that never finished become NotRun, and the totals are stored.
    /// Also used by the platform itself when it stops a run or the runner dies (step 4).
    /// </summary>
    public async Task<RunSummaryDto> FinishRunAsync(int runId, RunStatus status, string? reason = null)
    {
        if (!IsFinal(status))
            throw ApiException.BadRequest("A run can only finish as Completed, Stopped or Aborted.");

        var run = await GetOpenRunAsync(runId);
        var results = await db.TestResults.Include(r => r.TestCase).Include(r => r.Evidence)
            .Where(r => r.RunId == runId).ToListAsync();

        var now = Now;
        var closed = new List<TestResult>();
        foreach (var r in results.Where(r => r.Status != ResultStatus.Finished))
        {
            r.Status = ResultStatus.Finished;
            r.Outcome = ResultOutcome.NotRun;
            r.FinishedAt = now;
            closed.Add(r);
        }

        var totals = Count(results.Select(r => (r.Status, r.Outcome)));
        run.Status = status;
        run.StatusReason = reason;
        run.StartedAt ??= now;
        run.FinishedAt = now;
        run.Total = totals.Total;
        run.Passed = totals.Passed;
        run.Failed = totals.Failed;
        run.ExpectedFailed = totals.ExpectedFailed;
        run.Skipped = totals.Skipped;
        run.NotRun = totals.NotRun;
        await db.SaveChangesAsync();

        foreach (var r in closed) await events.ResultChangedAsync(ResultDto.From(r));
        return await PublishRunAsync(run);
    }

    // ---- Read side ---------------------------------------------------------------------

    public async Task<IReadOnlyList<RunSummaryDto>> ListRunsAsync(int? environmentId, int limit)
    {
        var runs = await db.Runs.AsNoTracking()
            .Where(r => environmentId == null || r.EnvironmentId == environmentId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync();

        // Finished runs carry stored totals; open runs are counted live from their results.
        var openIds = runs.Where(r => !IsFinal(r.Status)).Select(r => r.Id).ToList();
        var live = (await db.TestResults.AsNoTracking()
                .Where(r => openIds.Contains(r.RunId))
                .Select(r => new { r.RunId, r.Status, r.Outcome })
                .ToListAsync())
            .GroupBy(r => r.RunId)
            .ToDictionary(g => g.Key, g => Count(g.Select(x => (x.Status, x.Outcome))));

        return runs.Select(r => ToSummary(r, live.GetValueOrDefault(r.Id))).ToList();
    }

    /// <summary>
    /// B-02: compare two runs test by test. Without a base, the head run is compared with the
    /// previous run on the same environment.
    /// </summary>
    public async Task<RunComparisonDto> CompareAsync(int headId, int? baseId)
    {
        var head = await GetRunDetailAsync(headId);
        baseId ??= await db.Runs.AsNoTracking()
                       .Where(r => r.EnvironmentId == head.Run.EnvironmentId && r.CreatedAt < head.Run.CreatedAt)
                       .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
                       .Select(r => (int?)r.Id).FirstOrDefaultAsync()
                   ?? throw ApiException.NotFound($"Run {headId} is the first run on '{head.Run.EnvironmentName}'; pick a run to compare it with.");
        if (baseId == headId) throw ApiException.BadRequest("Pick two different runs.");
        var basis = await GetRunDetailAsync(baseId.Value);

        var items = RunComparer.Compare(
            basis.Results.Select(r => new ComparedOutcome(r.ExternalId, r.Outcome)),
            head.Results.Select(r => new ComparedOutcome(r.ExternalId, r.Outcome)));
        var baseById = basis.Results.ToDictionary(r => r.ExternalId);
        var headById = head.Results.ToDictionary(r => r.ExternalId);
        var rows = items.Select(i =>
        {
            baseById.TryGetValue(i.ExternalId, out var b);
            headById.TryGetValue(i.ExternalId, out var h);
            var any = (h ?? b)!;
            return new ComparisonRowDto(any.TestCaseId, i.ExternalId, any.Name, any.Layer, any.TestCaseRefs, any.Requirements,
                i.BaseOutcome, b?.Id, b?.BugRef, i.HeadOutcome, h?.Id, h?.BugRef, h?.FailureMessage, i.Group, i.Transition);
        }).ToList();

        bool? sameCode = basis.Run.CodeVersion is null || head.Run.CodeVersion is null
            ? null : basis.Run.CodeVersion == head.Run.CodeVersion;
        var counts = Enum.GetValues<ComparisonGroup>().ToDictionary(g => g, g => rows.Count(r => r.Group == g));
        return new RunComparisonDto(basis.Run, head.Run, basis.Run.EnvironmentId == head.Run.EnvironmentId, sameCode, counts, rows);
    }

    public async Task<RunDetailDto> GetRunDetailAsync(int runId)
    {
        var run = await db.Runs.AsNoTracking().SingleOrDefaultAsync(r => r.Id == runId)
                  ?? throw ApiException.NotFound($"Run {runId} does not exist.");
        var results = await db.TestResults.AsNoTracking()
            .Include(r => r.TestCase).Include(r => r.Evidence)
            .Where(r => r.RunId == runId)
            .OrderBy(r => r.Id)
            .ToListAsync();

        var totals = IsFinal(run.Status) ? null : Count(results.Select(r => (r.Status, r.Outcome)));
        return new RunDetailDto(ToSummary(run, totals), results.Select(ResultDto.From).ToList());
    }

    // ---- Helpers -------------------------------------------------------------------------

    public static RunTotals Count(IEnumerable<(ResultStatus Status, ResultOutcome? Outcome)> results)
    {
        int total = 0, passed = 0, failed = 0, expected = 0, skipped = 0, notRun = 0, pending = 0;
        foreach (var (status, outcome) in results)
        {
            total++;
            if (status != ResultStatus.Finished) { pending++; continue; }
            switch (outcome)
            {
                case ResultOutcome.Passed: passed++; break;
                case ResultOutcome.Failed or ResultOutcome.Error or ResultOutcome.UnexpectedPass: failed++; break;
                case ResultOutcome.ExpectedFail: expected++; break;
                case ResultOutcome.Skipped: skipped++; break;
                case ResultOutcome.NotRun: notRun++; break;
            }
        }
        return new RunTotals(total, passed, failed, expected, skipped, notRun, pending);
    }

    private static RunSummaryDto ToSummary(Run r, RunTotals? live) => new(
        r.Id, r.EnvironmentId, r.EnvironmentName, r.BaseUrl, r.Status, r.StatusReason, r.Trigger, r.Runner,
        r.CreatedAt, r.StartedAt, r.FinishedAt,
        r.StartedAt is DateTime s && r.FinishedAt is DateTime f ? (f - s).TotalMilliseconds : null,
        live ?? new RunTotals(r.Total, r.Passed, r.Failed, r.ExpectedFailed, r.Skipped, r.NotRun, 0),
        r.CodeVersion);

    private async Task<Run> GetRunAsync(int runId) =>
        await db.Runs.FindAsync(runId) ?? throw ApiException.NotFound($"Run {runId} does not exist.");

    /// <summary>A run that still accepts events. A finished run is history and is frozen.</summary>
    private async Task<Run> GetOpenRunAsync(int runId)
    {
        var run = await GetRunAsync(runId);
        if (IsFinal(run.Status))
            throw ApiException.Conflict($"Run {runId} is {run.Status} and no longer accepts results.");
        return run;
    }

    private async Task MarkRunningAsync(Run run, string? runner)
    {
        run.Status = RunStatus.Running;
        run.StartedAt = Now;
        if (runner is not null) run.Runner = runner;
        await db.SaveChangesAsync();
    }

    private async Task<TestCase> UpsertTestCaseAsync(ScenarioInfo info)
    {
        var testCase = db.TestCases.Local.FirstOrDefault(t => t.ExternalId == info.ExternalId)
                       ?? await db.TestCases.SingleOrDefaultAsync(t => t.ExternalId == info.ExternalId);
        if (testCase is null)
        {
            testCase = new TestCase { ExternalId = info.ExternalId, Name = info.Name, FirstSeenAt = Now };
            db.TestCases.Add(testCase);
        }
        // Descriptive fields follow the latest code (e.g. a docstring gained a TC id).
        // They are labels, not results, so updating them rewrites no history.
        testCase.Name = info.Name;
        if (info.Layer != TestLayer.Unknown) testCase.Layer = info.Layer;
        testCase.TestCaseRefs = info.TestCaseRefs ?? testCase.TestCaseRefs;
        testCase.Requirements = info.Requirements ?? testCase.Requirements;
        return testCase;
    }

    /// <summary>
    /// Finds the scenario's result in this run. A runner that skips the "collected" step
    /// may report a scenario directly, as long as it describes it.
    /// </summary>
    private async Task<TestResult> FindOrCreateResultAsync(Run run, string externalId, ScenarioInfo? info)
    {
        var result = await db.TestResults.Include(r => r.TestCase).Include(r => r.Evidence)
            .SingleOrDefaultAsync(r => r.RunId == run.Id && r.TestCase.ExternalId == externalId);
        if (result is not null) return result;

        if (info is null)
            throw ApiException.NotFound(
                $"Scenario '{externalId}' was not collected in run {run.Id}; send its 'scenario' description.");
        if (info.ExternalId != externalId)
            throw ApiException.BadRequest("scenario.externalId must match externalId.");

        result = new TestResult { Run = run, TestCase = await UpsertTestCaseAsync(info), Status = ResultStatus.Queued };
        db.TestResults.Add(result);
        return result;
    }

    private async Task<RunSummaryDto> PublishRunAsync(Run run)
    {
        RunTotals? live = null;
        if (!IsFinal(run.Status))
        {
            var rows = await db.TestResults.AsNoTracking().Where(r => r.RunId == run.Id)
                .Select(r => new { r.Status, r.Outcome }).ToListAsync();
            live = Count(rows.Select(r => (r.Status, r.Outcome)));
        }
        var dto = ToSummary(run, live);
        await events.RunChangedAsync(dto);
        return dto;
    }

    private async Task<ResultDto> PublishResultAsync(TestResult result)
    {
        var dto = ResultDto.From(result);
        await events.ResultChangedAsync(dto);
        return dto;
    }
}
