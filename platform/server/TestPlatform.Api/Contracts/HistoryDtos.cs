using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Contracts;

// ---- Test history (TM-04) --------------------------------------------------------------

public record TestCaseDto(
    int Id, string ExternalId, string Name, TestLayer Layer, string? TestCaseRefs, string? Requirements, DateTime FirstSeenAt);

public record StreakDto(
    HealthState? CurrentState, DateTime? Since, int? SinceRunId, int StreakLength,
    DateTime? LastPassedAt, int? LastPassedRunId, DateTime? LastFailedAt, int? LastFailedRunId,
    int Executions, int Regressions, int Recoveries)
{
    public static StreakDto From(StreakSummary s) => new(
        s.CurrentState, s.Since, s.SinceRunId, s.StreakLength, s.LastPassedAt, s.LastPassedRunId,
        s.LastFailedAt, s.LastFailedRunId, s.Executions, s.Regressions, s.Recoveries);
}

public record HistoryEntryDto(
    int ResultId, int RunId, DateTime At, RunStatus RunStatus, RunTrigger Trigger,
    ResultOutcome Outcome, HealthState? State, TransitionKind Transition, string? TransitionNote,
    double? DurationMs, string? BugRef, string? FailureMessage, int EvidenceCount, string? CodeVersion);

/// <summary>B-01: whether the test alternates between runs of the same code (see HistoryAnalyzer.Flakiness).</summary>
public record FlakinessDto(
    bool IsFlaky, int Flips, int ChangesWithCodeChange, int ChangesUnknownVersion, int Window, int ExecutionsConsidered)
{
    public static FlakinessDto From(FlakinessSummary f) =>
        new(f.IsFlaky, f.Flips, f.ChangesWithCodeChange, f.ChangesUnknownVersion, f.Window, f.ExecutionsConsidered);
}

/// <summary>One test on one environment: its timeline (oldest → newest), current streak and flakiness.</summary>
public record EnvironmentHistoryDto(
    int EnvironmentId, string EnvironmentName, StreakDto Streak,
    ResultOutcome? LatestOutcome, int? LatestRunId, IReadOnlyList<HistoryEntryDto> Entries, FlakinessDto Flakiness);

public record TestHistoryDto(TestCaseDto Test, IReadOnlyList<EnvironmentHistoryDto> Environments);

/// <summary>A row of the tests list: the test plus its current state on each environment.</summary>
public record TestSummaryDto(TestCaseDto Test, IReadOnlyList<EnvironmentStateDto> Environments);

public record EnvironmentStateDto(
    int EnvironmentId, string EnvironmentName, ResultOutcome? LatestOutcome, int? LatestRunId,
    DateTime? LatestAt, StreakDto Streak, FlakinessDto Flakiness);

public record FlakyTestDto(
    int TestCaseId, string Name, TestLayer Layer, int EnvironmentId, string EnvironmentName, int Flips, int ExecutionsConsidered);

// ---- Dashboard (TM-07) -------------------------------------------------------------------

/// <param name="PassRate">Passed ÷ executed.</param>
/// <param name="ExpectedRate">(Passed + expected failures) ÷ executed: the share of tests behaving as expected.</param>
public record TrendPointDto(
    int RunId, int EnvironmentId, string EnvironmentName, DateTime At, RunStatus Status,
    int Executed, int Passed, int Failed, int ExpectedFailed,
    double PassRate,
    double ExpectedRate);

public record FailingTestDto(
    int TestCaseId, string Name, TestLayer Layer, string? TestCaseRefs, string? Requirements,
    int EnvironmentId, string EnvironmentName,
    ResultOutcome Outcome, string? BugRef, string? FailureMessage,
    DateTime FailingSince, int FailingSinceRunId, int FailingForRuns,
    DateTime? LastPassedAt, int? LastPassedRunId,
    int LatestRunId, int LatestResultId);

public enum Decision { Go, NoGo, NoData }

public record VerdictDto(
    Decision Decision, string Summary, IReadOnlyList<string> Reasons, IReadOnlyList<string> Notes,
    int? BasedOnRunId, string? DefectSource);

public record EnvironmentOverviewDto(
    int EnvironmentId, string EnvironmentName, string BaseUrl, bool IsDefault,
    RunSummaryDto? LatestRun, RunSummaryDto? LatestFinishedRun, VerdictDto Verdict);

public record DashboardDto(
    DateTime GeneratedAt,
    IReadOnlyList<EnvironmentOverviewDto> Environments,
    IReadOnlyList<TrendPointDto> Trend,
    IReadOnlyList<FailingTestDto> CurrentlyFailing,
    IReadOnlyList<FlakyTestDto> FlakyTests);
