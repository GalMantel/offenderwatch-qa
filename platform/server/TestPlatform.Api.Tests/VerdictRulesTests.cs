using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Tests;

/// <summary>TM-07: the go / no-go rule (the same rule as the Part 4 dashboard).</summary>
public class VerdictRulesTests
{
    private static RunDetailDto Run(RunStatus status, params (string Name, ResultOutcome Outcome, string Reqs, string? Bug)[] results)
    {
        var summary = new RunSummaryDto(7, 1, "Gal", "https://x", status, null, RunTrigger.Manual, "pytest",
            DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow, 1000, RunReporter.Count(results.Select(r => (ResultStatus.Finished, (ResultOutcome?)r.Outcome))));
        return new RunDetailDto(summary, results.Select((r, i) => new ResultDto(i + 1, 7, i + 1, $"x::{r.Name}", r.Name, TestLayer.Api,
            null, r.Reqs, ResultStatus.Finished, r.Outcome, null, null, 10, r.Bug, null, null, [])).ToList());
    }

    private static readonly Defect[] AllClosed = [new("BUG-15", "crash", "Critical", "Closed", "FR-09")];

    [Fact]
    public void Go_when_complete_clean_and_no_blocking_defect()
    {
        var v = VerdictRules.Evaluate(Run(RunStatus.Completed, ("a", ResultOutcome.Passed, "FR-01", null)), AllClosed, "bugs.csv");
        Assert.Equal(Decision.Go, v.Decision);
        Assert.Empty(v.Reasons);
    }

    [Fact]
    public void No_data_without_a_finished_run() =>
        Assert.Equal(Decision.NoData, VerdictRules.Evaluate(null, AllClosed, "bugs.csv").Decision);

    [Theory]
    [InlineData(RunStatus.Stopped)]
    [InlineData(RunStatus.Aborted)]
    public void An_incomplete_run_is_no_go(RunStatus status)
    {
        var v = VerdictRules.Evaluate(Run(status, ("a", ResultOutcome.Passed, "FR-01", null)), AllClosed, "bugs.csv");
        Assert.Equal(Decision.NoGo, v.Decision);
        Assert.Contains(v.Reasons, r => r.Contains("incomplete"));
    }

    [Theory]
    [InlineData(ResultOutcome.Failed)]
    [InlineData(ResultOutcome.Error)]
    [InlineData(ResultOutcome.UnexpectedPass)]
    public void Any_unexpected_failure_is_no_go(ResultOutcome outcome)
    {
        var v = VerdictRules.Evaluate(Run(RunStatus.Completed, ("a", outcome, "", null)), AllClosed, "bugs.csv");
        Assert.Equal(Decision.NoGo, v.Decision);
        Assert.Contains(v.Reasons, r => r.Contains("unexpected failure"));
    }

    [Fact]
    public void A_known_bug_still_fails_its_requirement()
    {
        var v = VerdictRules.Evaluate(Run(RunStatus.Completed,
            ("a", ResultOutcome.Passed, "FR-01", null), ("b", ResultOutcome.ExpectedFail, "FR-09, API-03", "BUG-15")), AllClosed, "bugs.csv");
        Assert.Equal(Decision.NoGo, v.Decision);
        Assert.Contains(v.Reasons, r => r.Contains("2 of 3") && r.Contains("API-03") && r.Contains("FR-09"));
    }

    [Fact]
    public void Open_critical_or_high_defects_are_no_go_but_medium_is_not()
    {
        var run = Run(RunStatus.Completed, ("a", ResultOutcome.Passed, "FR-01", null));
        Defect[] defects =
        [
            new("BUG-09", "risk reset", "Critical", "Open", "FR-04"),
            new("BUG-01", "pager", "High", "Retest", "FR-01"),   // only Closed counts as resolved
            new("BUG-02", "search", "Medium", "Open", "FR-02"),
        ];
        var v = VerdictRules.Evaluate(run, defects, "bugs.csv");
        Assert.Equal(Decision.NoGo, v.Decision);
        Assert.Contains("1 Critical and 1 High defects not closed", v.Reasons);
        Assert.Equal(Decision.Go, VerdictRules.Evaluate(run, [defects[2]], "bugs.csv").Decision);
    }

    [Fact]
    public void Register_and_automation_are_cross_checked()
    {
        var v = VerdictRules.Evaluate(Run(RunStatus.Completed,
                ("crash", ResultOutcome.ExpectedFail, "", "BUG-15"), ("pager", ResultOutcome.UnexpectedPass, "", "BUG-01")),
            [new("BUG-15", "crash", "Critical", "Closed", ""), new("BUG-01", "pager", "High", "Open", "")], "bugs.csv");
        Assert.Contains(v.Notes, n => n.Contains("BUG-15 is Closed") && n.Contains("still reproduces"));
        Assert.Contains(v.Notes, n => n.Contains("BUG-01 is Open") && n.Contains("retest"));
    }

    [Fact]
    public void A_missing_defect_register_is_stated_not_ignored()
    {
        var v = VerdictRules.Evaluate(Run(RunStatus.Completed, ("a", ResultOutcome.Passed, "", null)), null, null);
        Assert.Contains(v.Notes, n => n.Contains("not found"));
    }
}
