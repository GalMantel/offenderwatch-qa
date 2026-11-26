using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

/// <summary>Where a test lands when two runs are compared (B-02).</summary>
public enum ComparisonGroup
{
    /// <summary>Healthy (passed or known bug) in the base run, failing in the head run.</summary>
    Regressed,
    /// <summary>Failing in the base run, healthy in the head run.</summary>
    Recovered,
    /// <summary>Only in the head run (a test that was added, or not collected before).</summary>
    New,
    /// <summary>Only in the base run (a test that was removed, or not collected now).</summary>
    Missing,
    /// <summary>Executed in one run only (skipped or not run in the other): no verdict either way.</summary>
    NotComparable,
    /// <summary>Known bug appeared or bug fixed: a change, but not a regression or a recovery.</summary>
    OtherChange,
    Unchanged,
}

public record ComparedOutcome(string ExternalId, ResultOutcome? Outcome);

public record ComparisonItem(
    string ExternalId, ResultOutcome? BaseOutcome, ResultOutcome? HeadOutcome, ComparisonGroup Group, TransitionKind Transition);

/// <summary>
/// B-02: compares two runs test by test, with the SAME states and transitions as the history
/// (TM-04), so "regressed" means the same thing on every page. Pure logic, unit-tested.
/// </summary>
public static class RunComparer
{
    public static IReadOnlyList<ComparisonItem> Compare(IEnumerable<ComparedOutcome> baseRun, IEnumerable<ComparedOutcome> headRun)
    {
        var before = baseRun.ToDictionary(r => r.ExternalId, r => r.Outcome);
        var after = headRun.ToDictionary(r => r.ExternalId, r => r.Outcome);
        var items = new List<ComparisonItem>();

        foreach (var id in before.Keys.Union(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var inBase = before.TryGetValue(id, out var b);
            var inHead = after.TryGetValue(id, out var h);
            if (!inBase) { items.Add(new(id, null, h, ComparisonGroup.New, TransitionKind.None)); continue; }
            if (!inHead) { items.Add(new(id, b, null, ComparisonGroup.Missing, TransitionKind.None)); continue; }

            var stateBefore = b is ResultOutcome bo ? HistoryAnalyzer.StateOf(bo) : null;
            var stateAfter = h is ResultOutcome ho ? HistoryAnalyzer.StateOf(ho) : null;
            if (stateBefore is null || stateAfter is null)
            {
                // Both not executed is simply unchanged; one side not executed cannot be judged.
                var group = stateBefore is null && stateAfter is null ? ComparisonGroup.Unchanged : ComparisonGroup.NotComparable;
                items.Add(new(id, b, h, group, TransitionKind.None));
                continue;
            }

            var transition = HistoryAnalyzer.Classify(stateBefore, stateAfter.Value);
            var g = transition switch
            {
                TransitionKind.Regression => ComparisonGroup.Regressed,
                TransitionKind.Recovery => ComparisonGroup.Recovered,
                TransitionKind.KnownBugAppeared or TransitionKind.BugFixed => ComparisonGroup.OtherChange,
                _ => ComparisonGroup.Unchanged,
            };
            items.Add(new(id, b, h, g, transition));
        }
        return items;
    }
}
