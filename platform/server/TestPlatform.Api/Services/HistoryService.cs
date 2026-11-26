using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>
/// Test history (TM-04) and the summary dashboard (TM-07), computed from the stored results.
/// History is per test AND per environment: comparing a run on one instance with a run on another
/// would show "transitions" that are only differences between two systems.
/// Nothing here is stored: it is derived on every request from the append-only results, so it can
/// never disagree with them.
/// </summary>
public class HistoryService(PlatformDbContext db, RunReporter reporter, DefectRegister defects, TimeProvider clock)
{
    private record Row(
        int ResultId, int RunId, int TestCaseId, int EnvironmentId, string EnvironmentName,
        DateTime At, RunStatus RunStatus, RunTrigger Trigger, ResultOutcome Outcome,
        double? DurationMs, string? BugRef, string? FailureMessage, int EvidenceCount, string? CodeVersion);

    // ---- TM-04 ---------------------------------------------------------------------------

    public async Task<IReadOnlyList<TestSummaryDto>> ListTestsAsync(int? environmentId)
    {
        var rows = await LoadRowsAsync(testCaseId: null, environmentId);
        var tests = await db.TestCases.AsNoTracking().OrderBy(t => t.ExternalId).ToListAsync();
        var byTest = rows.GroupBy(r => r.TestCaseId).ToDictionary(g => g.Key, g => g.ToList());

        return tests.Where(t => byTest.ContainsKey(t.Id)).Select(t => new TestSummaryDto(
            ToDto(t),
            byTest[t.Id].GroupBy(r => r.EnvironmentId).OrderBy(g => g.First().EnvironmentName).Select(g =>
            {
                var (_, summary, flakiness) = Analyze(g);
                var latest = g.Last();
                return new EnvironmentStateDto(g.Key, latest.EnvironmentName, latest.Outcome, latest.RunId, latest.At,
                    StreakDto.From(summary), FlakinessDto.From(flakiness));
            }).ToList())).ToList();
    }

    public async Task<TestHistoryDto> GetHistoryAsync(int testCaseId, int? environmentId)
    {
        var test = await db.TestCases.AsNoTracking().SingleOrDefaultAsync(t => t.Id == testCaseId)
                   ?? throw ApiException.NotFound($"Test {testCaseId} does not exist.");
        var rows = await LoadRowsAsync(testCaseId, environmentId);

        var environments = rows.GroupBy(r => r.EnvironmentId).OrderBy(g => g.First().EnvironmentName).Select(g =>
        {
            var list = g.ToList();
            var (annotated, summary, flakiness) = Analyze(list);
            var entries = list.Zip(annotated, (row, a) => new HistoryEntryDto(
                row.ResultId, row.RunId, row.At, row.RunStatus, row.Trigger, row.Outcome,
                a.State, a.Transition, a.Note, row.DurationMs, row.BugRef, row.FailureMessage, row.EvidenceCount,
                row.CodeVersion)).ToList();
            return new EnvironmentHistoryDto(g.Key, list[^1].EnvironmentName, StreakDto.From(summary),
                list[^1].Outcome, list[^1].RunId, entries, FlakinessDto.From(flakiness));
        }).ToList();

        return new TestHistoryDto(ToDto(test), environments);
    }

    // ---- TM-07 ---------------------------------------------------------------------------

    public async Task<DashboardDto> GetDashboardAsync(int trendLimit)
    {
        var envs = await db.Environments.AsNoTracking().Where(e => !e.IsArchived)
            .OrderByDescending(e => e.IsDefault).ThenBy(e => e.Name).ToListAsync();
        var register = defects.Load();
        var defectSource = register is null ? null : defects.Path;

        var overviews = new List<EnvironmentOverviewDto>();
        foreach (var env in envs)
        {
            var latest = (await reporter.ListRunsAsync(env.Id, 1)).FirstOrDefault();
            var latestFinishedId = await db.Runs.AsNoTracking()
                .Where(r => r.EnvironmentId == env.Id &&
                            (r.Status == RunStatus.Completed || r.Status == RunStatus.Stopped || r.Status == RunStatus.Aborted))
                .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
                .Select(r => (int?)r.Id).FirstOrDefaultAsync();
            var detail = latestFinishedId is int id ? await reporter.GetRunDetailAsync(id) : null;
            overviews.Add(new EnvironmentOverviewDto(env.Id, env.Name, env.BaseUrl, env.IsDefault,
                latest, detail?.Run, VerdictRules.Evaluate(detail, register, defectSource)));
        }

        var trend = (await reporter.ListRunsAsync(null, trendLimit))
            .Where(r => RunReporter.IsFinal(r.Status))
            .Reverse() // oldest → newest, the order a trend line is read in
            .Select(r =>
            {
                var t = r.Totals;
                var executed = t.Passed + t.Failed + t.ExpectedFailed;
                return new TrendPointDto(r.Id, r.EnvironmentId, r.EnvironmentName, r.StartedAt ?? r.CreatedAt, r.Status,
                    executed, t.Passed, t.Failed, t.ExpectedFailed,
                    executed == 0 ? 0 : Math.Round((double)t.Passed / executed, 4),
                    executed == 0 ? 0 : Math.Round((double)(t.Passed + t.ExpectedFailed) / executed, 4));
            }).ToList();

        var activeIds = envs.Select(e => e.Id).ToHashSet();
        var rows = (await LoadRowsAsync(null, null)).Where(r => activeIds.Contains(r.EnvironmentId)).ToList();
        var tests = await db.TestCases.AsNoTracking().ToDictionaryAsync(t => t.Id);
        var failing = new List<FailingTestDto>();
        var flaky = new List<FlakyTestDto>();
        foreach (var group in rows.GroupBy(r => (r.TestCaseId, r.EnvironmentId)))
        {
            var list = group.ToList();
            var (_, summary, flakiness) = Analyze(list);
            var test = tests[group.Key.TestCaseId];
            if (flakiness.IsFlaky)
                flaky.Add(new FlakyTestDto(test.Id, test.Name, test.Layer, list[^1].EnvironmentId, list[^1].EnvironmentName,
                    flakiness.Flips, flakiness.ExecutionsConsidered));
            if (summary.CurrentState != HealthState.Failing) continue;
            var latest = list.Last(r => HistoryAnalyzer.StateOf(r.Outcome) is not null);
            failing.Add(new FailingTestDto(test.Id, test.Name, test.Layer, test.TestCaseRefs, test.Requirements,
                latest.EnvironmentId, latest.EnvironmentName, latest.Outcome, latest.BugRef, latest.FailureMessage,
                summary.Since!.Value, summary.SinceRunId!.Value, summary.StreakLength,
                summary.LastPassedAt, summary.LastPassedRunId, latest.RunId, latest.ResultId));
        }

        return new DashboardDto(clock.GetUtcNow().UtcDateTime, overviews, trend,
            failing.OrderBy(f => f.FailingSince).ToList(), // longest-failing first
            flaky.OrderByDescending(f => f.Flips).ToList());
    }

    // ---- helpers ---------------------------------------------------------------------------

    private static (IReadOnlyList<AnnotatedPoint>, StreakSummary, FlakinessSummary) Analyze(IEnumerable<Row> ordered)
    {
        var annotated = HistoryAnalyzer.Annotate(
            ordered.Select(r => new HistoryPoint(r.ResultId, r.RunId, r.At, r.Outcome, r.BugRef, r.CodeVersion)));
        return (annotated, HistoryAnalyzer.Summarize(annotated), HistoryAnalyzer.Flakiness(annotated));
    }

    /// <summary>Finished results, oldest → newest by the time their run started.</summary>
    private async Task<List<Row>> LoadRowsAsync(int? testCaseId, int? environmentId)
    {
        var rows = await db.TestResults.AsNoTracking()
            .Where(r => r.Status == ResultStatus.Finished && r.Outcome != null)
            .Where(r => testCaseId == null || r.TestCaseId == testCaseId)
            .Where(r => environmentId == null || r.Run.EnvironmentId == environmentId)
            .Select(r => new Row(
                r.Id, r.RunId, r.TestCaseId, r.Run.EnvironmentId, r.Run.Environment.Name,
                r.Run.StartedAt ?? r.Run.CreatedAt, r.Run.Status, r.Run.Trigger, r.Outcome!.Value,
                r.DurationMs, r.BugRef, r.FailureMessage, r.Evidence.Count, r.Run.CodeVersion))
            .ToListAsync();
        return rows
            .Select(r => r with { FailureMessage = FirstLines(r.FailureMessage) })
            .OrderBy(r => r.At).ThenBy(r => r.RunId).ToList();
    }

    private static string? FirstLines(string? text) =>
        text is null ? null : text.Length <= 300 ? text : text[..300] + "…";

    private static TestCaseDto ToDto(TestCase t) =>
        new(t.Id, t.ExternalId, t.Name, t.Layer, t.TestCaseRefs, t.Requirements, t.FirstSeenAt);
}

/// <summary>
/// The go / no-go rule (TM-07), the same rule as the Part 4 dashboard, applied to the latest
/// FINISHED run of an environment. NO-GO if any of these holds, otherwise GO:
///   1. the latest run did not complete (stopped or aborted: the evidence is incomplete);
///   2. it has unexpected failures (Failed, Error, UnexpectedPass);
///   3. a requirement has a failing test (Failed, Error, or ExpectedFail = a known bug violates it);
///   4. a Critical or High defect is not Closed in the defect register (bugs.csv).
/// </summary>
public static class VerdictRules
{
    public static VerdictDto Evaluate(RunDetailDto? run, IReadOnlyList<Defect>? defects, string? defectSource)
    {
        if (run is null)
            return new VerdictDto(Decision.NoData, "No finished run on this environment yet.", [], [], null, defectSource);

        var reasons = new List<string>();
        var notes = new List<string>();
        var summary = run.Run;

        if (summary.Status != RunStatus.Completed)
            reasons.Add($"the latest run (#{summary.Id}) was {summary.Status.ToString().ToLowerInvariant()}, so its results are incomplete");

        var unexpected = run.Results.Where(r => HistoryAnalyzer.StateOf(r.Outcome ?? ResultOutcome.NotRun) == HealthState.Failing).ToList();
        if (unexpected.Count > 0)
            reasons.Add($"{unexpected.Count} unexpected failure{(unexpected.Count == 1 ? "" : "s")} in run #{summary.Id}");

        var requirementResults = run.Results
            .SelectMany(r => Split(r.Requirements).Select(req => (req, r.Outcome)))
            .GroupBy(x => x.req).ToList();
        var failingRequirements = requirementResults
            .Where(g => g.Any(x => x.Outcome is ResultOutcome.Failed or ResultOutcome.Error or ResultOutcome.ExpectedFail))
            .Select(g => g.Key).OrderBy(k => k).ToList();
        if (failingRequirements.Count > 0)
            reasons.Add($"{failingRequirements.Count} of {requirementResults.Count} automated requirements have failing tests ({string.Join(", ", failingRequirements)})");

        if (defects is null)
        {
            notes.Add("Defect register (bugs.csv) not found: defect severity is not part of this verdict.");
        }
        else
        {
            var blocking = defects.Where(d => d.Status != "Closed" && d.Severity is "Critical" or "High").ToList();
            var critical = blocking.Count(d => d.Severity == "Critical");
            var high = blocking.Count - critical;
            if (blocking.Count > 0)
            {
                var parts = new List<string>();
                if (critical > 0) parts.Add($"{critical} Critical");
                if (high > 0) parts.Add($"{high} High");
                reasons.Add($"{string.Join(" and ", parts)} defect{(blocking.Count == 1 ? "" : "s")} not closed");
            }

            // Cross-check the register against what the automation actually shows.
            var byId = defects.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var r in run.Results.Where(r => r.BugRef is not null))
            {
                if (!byId.TryGetValue(r.BugRef!, out var defect)) continue;
                if (r.Outcome == ResultOutcome.ExpectedFail && defect.Status == "Closed")
                    notes.Add($"{defect.Id} is Closed in the register, but {r.Name} still reproduces it in run #{summary.Id}.");
                if (r.Outcome == ResultOutcome.UnexpectedPass && defect.Status != "Closed")
                    notes.Add($"{defect.Id} is {defect.Status}, but {r.Name} passed in run #{summary.Id}: retest it.");
            }
        }

        notes.Add("Covers the automated suite and the defect register; manual test-case results stay in the test-case sheet (Part 1).");

        var decision = reasons.Count > 0 ? Decision.NoGo : Decision.Go;
        var text = decision == Decision.NoGo
            ? $"NO-GO: do not release. {Capitalise(string.Join("; ", reasons))}."
            : $"GO: run #{summary.Id} completed with no unexpected failures, every automated requirement passes, and no Critical/High defect is open.";
        return new VerdictDto(decision, text, reasons, notes.Distinct().ToList(), summary.Id, defectSource);
    }

    private static IEnumerable<string> Split(string? requirements) =>
        (requirements ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
