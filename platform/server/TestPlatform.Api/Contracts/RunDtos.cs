using System.ComponentModel.DataAnnotations;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Contracts;

// ---- Reporting contract (what a runner sends) ---------------------------------------
// Runner-agnostic: scenarios are identified by the runner's own stable id (ExternalId),
// so a runner never needs to know the platform's database ids.

public class CreateRunRequest
{
    /// <summary>Environment to run against. Omit to use the default environment.</summary>
    public int? EnvironmentId { get; set; }
    public RunTrigger Trigger { get; set; } = RunTrigger.Api;
    [StringLength(50)] public string? Runner { get; set; }
}

public class StartRunRequest
{
    /// <summary>Name of the runner, e.g. "pytest".</summary>
    [StringLength(50)] public string? Runner { get; set; }
    /// <summary>
    /// Version of the test code, e.g. a git commit plus a fingerprint of uncommitted changes.
    /// Flakiness (B-01) only compares runs of the same code version.
    /// </summary>
    [StringLength(100)] public string? CodeVersion { get; set; }
}

public class ScenarioInfo
{
    /// <summary>Stable id from the runner, e.g. a pytest node id.</summary>
    [Required, StringLength(500, MinimumLength = 1)] public string ExternalId { get; set; } = "";
    [Required, StringLength(300, MinimumLength = 1)] public string Name { get; set; } = "";
    public TestLayer Layer { get; set; } = TestLayer.Unknown;
    /// <summary>Test-case ids, e.g. "TC-19".</summary>
    [StringLength(200)] public string? TestCaseRefs { get; set; }
    /// <summary>Requirement ids, e.g. "FR-03, API-03".</summary>
    [StringLength(200)] public string? Requirements { get; set; }
}

public class ScenariosCollectedRequest
{
    [Required, MinLength(1)] public List<ScenarioInfo> Scenarios { get; set; } = [];
}

public class ScenarioStartedRequest
{
    [Required, StringLength(500, MinimumLength = 1)] public string ExternalId { get; set; } = "";
    /// <summary>Only needed if the scenario was not reported in the collected list.</summary>
    public ScenarioInfo? Scenario { get; set; }
}

public class ScenarioFinishedRequest
{
    [Required, StringLength(500, MinimumLength = 1)] public string ExternalId { get; set; } = "";
    [Required] public ResultOutcome? Outcome { get; set; }
    [Range(0, double.MaxValue)] public double? DurationMs { get; set; }
    /// <summary>Bug id behind an expected failure, e.g. "BUG-04".</summary>
    [StringLength(50)] public string? BugRef { get; set; }
    [StringLength(20_000)] public string? FailureMessage { get; set; }
    [StringLength(200_000)] public string? StackTrace { get; set; }
    /// <summary>Only needed if the scenario was not reported before.</summary>
    public ScenarioInfo? Scenario { get; set; }
}

public class FinishRunRequest
{
    /// <summary>Completed, Stopped or Aborted.</summary>
    [Required] public RunStatus? Status { get; set; }
    /// <summary>Optional explanation, e.g. why the runner aborted.</summary>
    [StringLength(500)] public string? Reason { get; set; }
}

/// <summary>Start the suite from the platform (TM-02).</summary>
public class LaunchRunRequest
{
    /// <summary>Environment to run against. Omit to use the default environment.</summary>
    public int? EnvironmentId { get; set; }
    /// <summary>Optional pytest marker to run only one layer: "api" or "ui". Omit for the full suite.</summary>
    [StringLength(20)] public string? Marker { get; set; }
}

// ---- Read models --------------------------------------------------------------------

public record RunTotals(int Total, int Passed, int Failed, int ExpectedFailed, int Skipped, int NotRun, int Pending);

public record RunSummaryDto(
    int Id, int EnvironmentId, string EnvironmentName, string BaseUrl,
    RunStatus Status, string? StatusReason, RunTrigger Trigger, string? Runner,
    DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt, double? DurationMs,
    RunTotals Totals, string? CodeVersion = null);

public record EvidenceDto(
    int Id, EvidenceKind Kind, string ContentType, long SizeBytes, string Sha256, DateTime CreatedAt, string Url)
{
    public static EvidenceDto From(Evidence e) =>
        new(e.Id, e.Kind, e.ContentType, e.SizeBytes, e.Sha256, e.CreatedAt, $"/api/evidence/{e.Id}");
}

public record ResultDto(
    int Id, int RunId, int TestCaseId, string ExternalId, string Name, TestLayer Layer,
    string? TestCaseRefs, string? Requirements,
    ResultStatus Status, ResultOutcome? Outcome, DateTime? StartedAt, DateTime? FinishedAt, double? DurationMs,
    string? BugRef, string? FailureMessage, string? StackTrace,
    IReadOnlyList<EvidenceDto> Evidence)
{
    public static ResultDto From(TestResult r) => new(
        r.Id, r.RunId, r.TestCaseId, r.TestCase.ExternalId, r.TestCase.Name, r.TestCase.Layer,
        r.TestCase.TestCaseRefs, r.TestCase.Requirements,
        r.Status, r.Outcome, r.StartedAt, r.FinishedAt, r.DurationMs,
        r.BugRef, r.FailureMessage, r.StackTrace,
        r.Evidence.OrderBy(e => e.Id).Select(EvidenceDto.From).ToList());
}

public record RunDetailDto(RunSummaryDto Run, IReadOnlyList<ResultDto> Results);
