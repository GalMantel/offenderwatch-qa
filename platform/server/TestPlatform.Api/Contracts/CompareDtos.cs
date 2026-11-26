using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Contracts;

public record ComparisonRowDto(
    int TestCaseId, string ExternalId, string Name, TestLayer Layer, string? TestCaseRefs, string? Requirements,
    ResultOutcome? BaseOutcome, int? BaseResultId, string? BaseBugRef,
    ResultOutcome? HeadOutcome, int? HeadResultId, string? HeadBugRef, string? HeadFailureMessage,
    ComparisonGroup Group, TransitionKind Transition);

/// <param name="Base">The older run, the reference.</param>
/// <param name="Head">The newer run, the one being judged.</param>
/// <param name="SameEnvironment">False when the runs tested different environments: differences may be environmental.</param>
/// <param name="SameCode">True / false when both runs reported their test code version; null when unknown.</param>
public record RunComparisonDto(
    RunSummaryDto Base, RunSummaryDto Head, bool SameEnvironment, bool? SameCode,
    IReadOnlyDictionary<ComparisonGroup, int> Counts,
    IReadOnlyList<ComparisonRowDto> Rows);
