using TestPlatform.Api.Data;
using TestPlatform.Api.Services;
using static TestPlatform.Api.Data.ResultOutcome;

namespace TestPlatform.Api.Tests;

/// <summary>B-02: two runs compared test by test, with the same states as the history.</summary>
public class RunComparerTests
{
    private static ComparisonGroup GroupOf(ResultOutcome? before, ResultOutcome? after)
    {
        var baseRun = before is null ? [] : new[] { new ComparedOutcome("x::t", before) };
        var headRun = after is null ? [] : new[] { new ComparedOutcome("x::t", after) };
        return RunComparer.Compare(baseRun, headRun).Single().Group;
    }

    [Theory]
    [InlineData(Passed, Failed, ComparisonGroup.Regressed)]
    [InlineData(Passed, Error, ComparisonGroup.Regressed)]
    [InlineData(ExpectedFail, UnexpectedPass, ComparisonGroup.Regressed)]   // a known bug that suddenly passes needs a look
    [InlineData(Failed, Passed, ComparisonGroup.Recovered)]
    [InlineData(UnexpectedPass, ExpectedFail, ComparisonGroup.Recovered)]
    [InlineData(Passed, ExpectedFail, ComparisonGroup.OtherChange)]       // known bug appeared: not a regression
    [InlineData(ExpectedFail, Passed, ComparisonGroup.OtherChange)]       // bug fixed
    [InlineData(Passed, Passed, ComparisonGroup.Unchanged)]
    [InlineData(ExpectedFail, ExpectedFail, ComparisonGroup.Unchanged)]   // the same known bug is not news
    [InlineData(Failed, Failed, ComparisonGroup.Unchanged)]
    [InlineData(Passed, NotRun, ComparisonGroup.NotComparable)]           // e.g. the head run was stopped
    [InlineData(Skipped, Failed, ComparisonGroup.NotComparable)]
    [InlineData(NotRun, Skipped, ComparisonGroup.Unchanged)]
    public void Each_pair_of_outcomes_lands_in_one_group(ResultOutcome before, ResultOutcome after, ComparisonGroup expected) =>
        Assert.Equal(expected, GroupOf(before, after));

    [Fact]
    public void A_test_only_in_the_newer_run_is_new_and_only_in_the_older_run_is_missing()
    {
        Assert.Equal(ComparisonGroup.New, GroupOf(null, Passed));
        Assert.Equal(ComparisonGroup.Missing, GroupOf(Passed, null));
    }

    [Fact]
    public void Every_test_of_both_runs_appears_once()
    {
        var items = RunComparer.Compare(
            [new("a", Passed), new("b", Passed), new("c", ExpectedFail)],
            [new("b", Failed), new("c", ExpectedFail), new("d", Passed)]);
        Assert.Equal(["a", "b", "c", "d"], items.Select(i => i.ExternalId));
        Assert.Equal([ComparisonGroup.Missing, ComparisonGroup.Regressed, ComparisonGroup.Unchanged, ComparisonGroup.New],
            items.Select(i => i.Group));
    }
}
