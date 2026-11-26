using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>
/// How a result compares with what is EXPECTED of the test (TM-04).
///   Passing  - passed.
///   KnownBug - failed because of its documented bug (xfail / BUG-xx). Expected while the bug is open.
///   Failing  - anything nobody expected: Failed, Error, or UnexpectedPass (a known-bug test that
///              passed: the bug may be fixed, or the test stopped testing; same rule as xfail_strict).
/// Skipped and NotRun results were not executed and have no state.
/// </summary>
public enum HealthState { Passing, KnownBug, Failing }

public enum TransitionKind
{
    None,
    /// <summary>Healthy (Passing or KnownBug) → Failing.</summary>
    Regression,
    /// <summary>Failing → healthy (Passing or KnownBug).</summary>
    Recovery,
    /// <summary>Passing → KnownBug: the test now fails because of a documented bug.</summary>
    KnownBugAppeared,
    /// <summary>KnownBug → Passing: the bug is fixed and the test is no longer marked as known-bug.</summary>
    BugFixed,
}

/// <summary>One result of one test, as input to the analysis. Ordered oldest → newest by the caller.</summary>
public record HistoryPoint(int ResultId, int RunId, DateTime At, ResultOutcome Outcome, string? BugRef, string? CodeVersion = null);

/// <summary>
/// B-01: does the outcome alternate while the test code stays the same?
/// </summary>
/// <param name="Flips">State changes between consecutive executions of the SAME code version.</param>
/// <param name="ChangesWithCodeChange">State changes that came with a code change: explained, not counted.</param>
/// <param name="ChangesUnknownVersion">State changes where a run did not report its code version: cannot be judged.</param>
public record FlakinessSummary(
    bool IsFlaky, int Flips, int ChangesWithCodeChange, int ChangesUnknownVersion, int Window, int ExecutionsConsidered);

public record AnnotatedPoint(HistoryPoint Point, HealthState? State, TransitionKind Transition, string? Note);

/// <summary>Answers: when did it start failing, when did it last pass, how often did it change?</summary>
/// <param name="Since">Time of the first result of the current streak, e.g. "failing since".</param>
/// <param name="StreakLength">Executed results in the current streak.</param>
public record StreakSummary(
    HealthState? CurrentState,
    DateTime? Since,
    int? SinceRunId,
    int StreakLength,
    DateTime? LastPassedAt,
    int? LastPassedRunId,
    DateTime? LastFailedAt,
    int? LastFailedRunId,
    int Executions,
    int Regressions,
    int Recoveries);

/// <summary>
/// Pure history logic (no database), so it can be unit-tested on its own (B-06).
/// Compares each executed result with the previous EXECUTED result of the same test on the same
/// environment; results that were not executed are shown but never cause or hide a transition.
/// </summary>
public static class HistoryAnalyzer
{
    public static HealthState? StateOf(ResultOutcome outcome) => outcome switch
    {
        ResultOutcome.Passed => HealthState.Passing,
        ResultOutcome.ExpectedFail => HealthState.KnownBug,
        ResultOutcome.Failed or ResultOutcome.Error or ResultOutcome.UnexpectedPass => HealthState.Failing,
        _ => null, // Skipped, NotRun
    };

    public static TransitionKind Classify(HealthState? previous, HealthState current) => (previous, current) switch
    {
        (null, _) => TransitionKind.None, // first execution: nothing to compare with
        var (p, c) when p == c => TransitionKind.None,
        (HealthState.Passing or HealthState.KnownBug, HealthState.Failing) => TransitionKind.Regression,
        (HealthState.Failing, HealthState.Passing or HealthState.KnownBug) => TransitionKind.Recovery,
        (HealthState.Passing, HealthState.KnownBug) => TransitionKind.KnownBugAppeared,
        (HealthState.KnownBug, HealthState.Passing) => TransitionKind.BugFixed,
        _ => TransitionKind.None,
    };

    public static IReadOnlyList<AnnotatedPoint> Annotate(IEnumerable<HistoryPoint> ordered)
    {
        var annotated = new List<AnnotatedPoint>();
        HealthState? previous = null;
        foreach (var point in ordered)
        {
            var state = StateOf(point.Outcome);
            if (state is null)
            {
                annotated.Add(new(point, null, TransitionKind.None, "Not executed; ignored for transitions."));
                continue;
            }
            var transition = Classify(previous, state.Value);
            annotated.Add(new(point, state, transition, NoteFor(transition, point)));
            previous = state;
        }
        return annotated;
    }

    public static StreakSummary Summarize(IReadOnlyList<AnnotatedPoint> annotated)
    {
        var executed = annotated.Where(a => a.State is not null).ToList();
        var lastPassed = executed.LastOrDefault(a => a.State == HealthState.Passing);
        var lastFailed = executed.LastOrDefault(a => a.State == HealthState.Failing);

        HealthState? current = executed.Count > 0 ? executed[^1].State : null;
        AnnotatedPoint? streakStart = null;
        var length = 0;
        for (var i = executed.Count - 1; i >= 0 && executed[i].State == current; i--)
        {
            streakStart = executed[i];
            length++;
        }

        return new StreakSummary(
            current,
            streakStart?.Point.At, streakStart?.Point.RunId, length,
            lastPassed?.Point.At, lastPassed?.Point.RunId,
            lastFailed?.Point.At, lastFailed?.Point.RunId,
            executed.Count,
            executed.Count(a => a.Transition == TransitionKind.Regression),
            executed.Count(a => a.Transition == TransitionKind.Recovery));
    }

    public const int FlakinessWindow = 10;
    public const int FlakinessThreshold = 2;

    /// <summary>
    /// B-01 rule: a test is FLAKY on an environment when, within its last 10 executions there, its
    /// state changed at least twice between consecutive runs of the SAME test code (e.g. pass → fail
    /// → pass, or known bug → unexpected pass → known bug).
    ///  - Same code only: a change that comes with a code change (a fix, a broken test, a new xfail
    ///    mark) has a cause and is not flakiness.
    ///  - Two changes, not one: a single regression is a regression; it takes a return to call it
    ///    an alternation.
    ///  - Unknown version: a run that did not report its code version cannot be judged, so its
    ///    changes are reported separately and never counted (no guessing).
    ///  - Last 10 executions: a test that was flaky months ago and is stable now is not flagged.
    /// </summary>
    public static FlakinessSummary Flakiness(IReadOnlyList<AnnotatedPoint> annotated, int window = FlakinessWindow)
    {
        var recent = annotated.Where(a => a.State is not null).TakeLast(window).ToList();
        int flips = 0, withCodeChange = 0, unknown = 0;
        for (var i = 1; i < recent.Count; i++)
        {
            if (recent[i].State == recent[i - 1].State) continue;
            string? before = recent[i - 1].Point.CodeVersion, after = recent[i].Point.CodeVersion;
            if (before is null || after is null) unknown++;
            else if (before != after) withCodeChange++;
            else flips++;
        }
        return new FlakinessSummary(flips >= FlakinessThreshold, flips, withCodeChange, unknown, window, recent.Count);
    }

    private static string? NoteFor(TransitionKind transition, HistoryPoint point) => (transition, point.Outcome) switch
    {
        (TransitionKind.Regression, ResultOutcome.UnexpectedPass) =>
            $"Passed although marked as {point.BugRef ?? "a known bug"}: retest the bug; it may be fixed, or the test stopped testing.",
        (TransitionKind.Regression, _) => "Started failing unexpectedly.",
        (TransitionKind.Recovery, ResultOutcome.ExpectedFail) => $"Back to its expected result ({point.BugRef ?? "known bug"}).",
        (TransitionKind.Recovery, _) => "Passing again.",
        (TransitionKind.KnownBugAppeared, _) => $"Now fails because of {point.BugRef ?? "a documented bug"}.",
        (TransitionKind.BugFixed, _) => "Passes: the known bug is fixed.",
        _ => null,
    };
}
