using TestPlatform.Api.Data;
using TestPlatform.Api.Services;
using static TestPlatform.Api.Data.ResultOutcome;

namespace TestPlatform.Api.Tests;

/// <summary>TM-04: transitions and streaks are computed against what is EXPECTED of a test.</summary>
public class HistoryAnalyzerTests
{
    private static readonly DateTime T0 = new(2026, 11, 26, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>One result per run, run ids 1..n, an hour apart, oldest first.</summary>
    private static IReadOnlyList<AnnotatedPoint> Annotate(params ResultOutcome[] outcomes) =>
        HistoryAnalyzer.Annotate(outcomes.Select((o, i) =>
            new HistoryPoint(ResultId: 100 + i, RunId: i + 1, At: T0.AddHours(i), o, o is ExpectedFail or UnexpectedPass ? "BUG-15" : null)));

    private static TransitionKind[] Transitions(params ResultOutcome[] outcomes) =>
        Annotate(outcomes).Select(a => a.Transition).ToArray();

    [Theory]
    [InlineData(Passed, HealthState.Passing)]
    [InlineData(ExpectedFail, HealthState.KnownBug)]
    [InlineData(Failed, HealthState.Failing)]
    [InlineData(Error, HealthState.Failing)]
    [InlineData(UnexpectedPass, HealthState.Failing)] // a known-bug test that passed: someone must look
    [InlineData(Skipped, null)]
    [InlineData(NotRun, null)]
    public void Each_outcome_maps_to_its_state(ResultOutcome outcome, HealthState? expected) =>
        Assert.Equal(expected, HistoryAnalyzer.StateOf(outcome));

    [Fact]
    public void First_execution_is_never_a_transition() =>
        Assert.Equal([TransitionKind.None], Transitions(Failed));

    [Fact]
    public void Pass_then_fail_is_a_regression_and_fail_then_pass_a_recovery() =>
        Assert.Equal(
            [TransitionKind.None, TransitionKind.Regression, TransitionKind.None, TransitionKind.Recovery],
            Transitions(Passed, Failed, Failed, Passed));

    [Fact]
    public void Error_counts_as_a_failure() =>
        Assert.Equal([TransitionKind.None, TransitionKind.Regression], Transitions(Passed, Error));

    [Fact]
    public void Known_bug_staying_a_known_bug_is_not_a_change() =>
        Assert.All(Transitions(ExpectedFail, ExpectedFail, ExpectedFail), t => Assert.Equal(TransitionKind.None, t));

    [Fact]
    public void Unexpected_pass_of_a_known_bug_is_a_regression_then_back_to_expected_is_a_recovery()
    {
        // The real BUG-15 timing race found in Part 3: xfail -> XPASS -> xfail.
        var annotated = Annotate(ExpectedFail, UnexpectedPass, ExpectedFail);
        Assert.Equal([TransitionKind.None, TransitionKind.Regression, TransitionKind.Recovery],
            annotated.Select(a => a.Transition));
        Assert.Contains("BUG-15", annotated[1].Note);
        Assert.Contains("retest", annotated[1].Note);
    }

    [Fact]
    public void Passing_to_known_bug_and_back_are_reported_but_are_not_regressions() =>
        Assert.Equal([TransitionKind.None, TransitionKind.KnownBugAppeared, TransitionKind.BugFixed],
            Transitions(Passed, ExpectedFail, Passed));

    [Theory]
    [InlineData(Skipped)]
    [InlineData(NotRun)]
    public void Results_that_were_not_executed_neither_cause_nor_hide_a_transition(ResultOutcome notExecuted)
    {
        // P, (not executed), F: the regression is still detected at the failure, compared with the pass.
        var annotated = Annotate(Passed, notExecuted, Failed);
        Assert.Equal([TransitionKind.None, TransitionKind.None, TransitionKind.Regression], annotated.Select(a => a.Transition));
        Assert.Null(annotated[1].State);
        // and P, (not executed), P is no change at all
        Assert.All(Transitions(Passed, notExecuted, Passed), t => Assert.Equal(TransitionKind.None, t));
    }

    [Fact]
    public void Streak_answers_failing_since_and_last_passed()
    {
        // runs:   1 P, 2 P, 3 F, 4 (stopped), 5 F
        var summary = HistoryAnalyzer.Summarize(Annotate(Passed, Passed, Failed, NotRun, Failed));
        Assert.Equal(HealthState.Failing, summary.CurrentState);
        Assert.Equal(3, summary.SinceRunId);            // failing since run 3, not run 5
        Assert.Equal(T0.AddHours(2), summary.Since);
        Assert.Equal(2, summary.StreakLength);          // runs 3 and 5; run 4 did not execute
        Assert.Equal(2, summary.LastPassedRunId);
        Assert.Equal(5, summary.LastFailedRunId);
        Assert.Equal(4, summary.Executions);
        Assert.Equal(1, summary.Regressions);
        Assert.Equal(0, summary.Recoveries);
    }

    [Fact]
    public void Streak_of_a_test_that_never_executed_is_empty()
    {
        var summary = HistoryAnalyzer.Summarize(Annotate(Skipped, NotRun));
        Assert.Null(summary.CurrentState);
        Assert.Null(summary.Since);
        Assert.Equal(0, summary.StreakLength);
        Assert.Equal(0, summary.Executions);
    }

    // ---- B-01 flakiness: alternation between runs of the SAME test code ------------------

    private static FlakinessSummary Flakiness(params (ResultOutcome Outcome, string? Version)[] runs) =>
        HistoryAnalyzer.Flakiness(HistoryAnalyzer.Annotate(runs.Select((r, i) =>
            new HistoryPoint(100 + i, i + 1, T0.AddHours(i), r.Outcome, null, r.Version))));

    [Fact]
    public void Pass_fail_pass_on_the_same_code_is_flaky()
    {
        var f = Flakiness((Passed, "v1"), (Failed, "v1"), (Passed, "v1"));
        Assert.True(f.IsFlaky);
        Assert.Equal(2, f.Flips);
    }

    [Fact]
    public void The_original_bug_15_race_is_flaky()
    {
        // xfail / XPASS alternating with the test code unchanged: what the BUG-15 test did before its fix.
        var f = Flakiness((ExpectedFail, "v1"), (UnexpectedPass, "v1"), (UnexpectedPass, "v1"), (ExpectedFail, "v1"));
        Assert.True(f.IsFlaky);
    }

    [Fact]
    public void A_break_and_fix_that_came_with_code_changes_is_not_flaky()
    {
        // The recorded deliverable runs #1-#3: the test was changed for run 2 and restored for run 3.
        var f = Flakiness((Passed, "a1"), (Failed, "a1+dirty.x"), (Passed, "a1"));
        Assert.False(f.IsFlaky);
        Assert.Equal((0, 2), (f.Flips, f.ChangesWithCodeChange));
    }

    [Fact]
    public void A_single_regression_is_not_flaky() =>
        Assert.False(Flakiness((Passed, "v1"), (Passed, "v1"), (Failed, "v1"), (Failed, "v1")).IsFlaky);

    [Fact]
    public void Runs_without_a_code_version_are_never_judged()
    {
        var f = Flakiness((Passed, null), (Failed, null), (Passed, null));
        Assert.False(f.IsFlaky);
        Assert.Equal((0, 2), (f.Flips, f.ChangesUnknownVersion));
    }

    [Fact]
    public void Only_the_last_ten_executions_count()
    {
        // Flaky long ago (runs 1-3), then 10 stable runs: no longer flagged.
        var runs = new List<(ResultOutcome, string?)> { (Passed, "v1"), (Failed, "v1"), (Passed, "v1") };
        runs.AddRange(Enumerable.Repeat<(ResultOutcome, string?)>((Passed, "v1"), 10));
        var f = Flakiness(runs.ToArray());
        Assert.False(f.IsFlaky);
        Assert.Equal(10, f.ExecutionsConsidered);
    }

    [Fact]
    public void Not_executed_results_do_not_break_or_create_a_flip() =>
        Assert.True(Flakiness((Passed, "v1"), (NotRun, "v1"), (Failed, "v1"), (Skipped, "v1"), (Passed, "v1")).IsFlaky);

    [Fact]
    public void Counts_every_regression_and_recovery()
    {
        var summary = HistoryAnalyzer.Summarize(Annotate(Passed, Failed, Passed, Failed, Passed));
        Assert.Equal(2, summary.Regressions);
        Assert.Equal(2, summary.Recoveries);
        Assert.Equal(HealthState.Passing, summary.CurrentState);
        Assert.Equal(5, summary.SinceRunId);
    }
}
