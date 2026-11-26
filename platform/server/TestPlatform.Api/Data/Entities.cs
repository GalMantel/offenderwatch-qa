namespace TestPlatform.Api.Data;

// The platform's data model (TM-05). Enums are stored as text, so the SQLite file
// stays readable with any DB browser.

/// <summary>A target environment a run executes against (TM-01).</summary>
public class TestEnvironment
{
    public int Id { get; set; }
    public required string Name { get; set; }
    /// <summary>Base URL of the application under test, e.g. https://host/AQApplication/Gal.</summary>
    public required string BaseUrl { get; set; }
    public bool IsDefault { get; set; }
    /// <summary>
    /// An environment that already has runs is archived instead of deleted,
    /// so the history of those runs stays intact (append-only, TM-05).
    /// </summary>
    public bool IsArchived { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<Run> Runs { get; set; } = [];
}

public enum RunStatus { Queued, Running, Completed, Stopped, Aborted }
public enum RunTrigger { Manual, Api, Scheduled }

/// <summary>One execution of the suite against one environment (TM-02).</summary>
public class Run
{
    public int Id { get; set; }
    public int EnvironmentId { get; set; }
    public TestEnvironment Environment { get; set; } = null!;
    /// <summary>
    /// Copy of the environment's name and URL at start time. Editing the environment later
    /// must not rewrite which URL a past run actually tested (TM-01, TM-05).
    /// </summary>
    public required string EnvironmentName { get; set; }
    public required string BaseUrl { get; set; }
    public RunStatus Status { get; set; }
    /// <summary>Why a run ended the way it did, e.g. "Stopped by user" or "pytest exited with code 3".</summary>
    public string? StatusReason { get; set; }
    public RunTrigger Trigger { get; set; }
    /// <summary>Which runner reported the run, e.g. "pytest". Keeps the contract runner-agnostic.</summary>
    public string? Runner { get; set; }
    /// <summary>Version of the test code the run executed (B-01). Null when the runner did not report it.</summary>
    public string? CodeVersion { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }

    // Totals are stored when the run ends, so the runs list does not aggregate every result.
    // Failed = Failed + Error + UnexpectedPass: everything nobody expected.
    // ExpectedFailed = known bugs (xfail / BUG-xx), counted apart from real failures.
    public int Total { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int ExpectedFailed { get; set; }
    public int Skipped { get; set; }
    /// <summary>Scenarios that never finished because the run was stopped or aborted.</summary>
    public int NotRun { get; set; }

    public List<TestResult> Results { get; set; } = [];
}

public enum TestLayer { Unknown, Api, Ui }

/// <summary>
/// A test scenario, identified by its stable runner id (pytest node id).
/// Created the first time a run reports it, then reused, so history groups by it (TM-04).
/// </summary>
public class TestCase
{
    public int Id { get; set; }
    /// <summary>Stable id from the runner, e.g. tests/api/test_offenders_api.py::test_x[case].</summary>
    public required string ExternalId { get; set; }
    public required string Name { get; set; }
    public TestLayer Layer { get; set; }
    /// <summary>Test-case ids from the docstring, e.g. "TC-19".</summary>
    public string? TestCaseRefs { get; set; }
    /// <summary>Requirement ids from the docstring, e.g. "FR-03, API-03".</summary>
    public string? Requirements { get; set; }
    public DateTime FirstSeenAt { get; set; }

    public List<TestResult> Results { get; set; } = [];
}

public enum ResultStatus { Queued, Running, Finished }

/// <summary>
/// Final outcome of a scenario. ExpectedFail / UnexpectedPass keep the meaning of
/// xfail (a documented BUG-xx) apart from a real, unexpected failure (§5.2).
/// </summary>
public enum ResultOutcome { Passed, Failed, Error, ExpectedFail, UnexpectedPass, Skipped, NotRun }

/// <summary>The result of one scenario in one run. Immutable once Finished (TM-05).</summary>
public class TestResult
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public Run Run { get; set; } = null!;
    public int TestCaseId { get; set; }
    public TestCase TestCase { get; set; } = null!;

    public ResultStatus Status { get; set; }
    public ResultOutcome? Outcome { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public double? DurationMs { get; set; }
    /// <summary>Bug id for expected failures, e.g. "BUG-04".</summary>
    public string? BugRef { get; set; }
    public string? FailureMessage { get; set; }
    public string? StackTrace { get; set; }

    public List<Evidence> Evidence { get; set; } = [];
}

public enum EvidenceKind { Log, Screenshot, FailureScreenshot, HttpExchange }

/// <summary>
/// Metadata of one evidence file stored on disk (TM-08). The SHA-256 proves the file
/// was not changed after it was stored. Rows are never updated or deleted.
/// </summary>
public class Evidence
{
    public int Id { get; set; }
    public int TestResultId { get; set; }
    public TestResult TestResult { get; set; } = null!;
    public EvidenceKind Kind { get; set; }
    /// <summary>Path relative to the artifacts folder.</summary>
    public required string RelativePath { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public required string Sha256 { get; set; }
    public DateTime CreatedAt { get; set; }
}

public enum TestDataKind { Offender, Location }
public enum CleanupStatus { Pending, Deleted, AlreadyGone, Blocked, Failed }

/// <summary>Data a scenario created on the target environment, attributed to its run (TM-06).</summary>
public class TestDataRecord
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public Run Run { get; set; } = null!;
    /// <summary>The scenario that created it; null if created outside a scenario (e.g. a session fixture).</summary>
    public int? TestCaseId { get; set; }
    public TestCase? TestCase { get; set; }
    public TestDataKind Kind { get; set; }
    /// <summary>The id the application under test gave the record.</summary>
    public required string ExternalId { get; set; }
    /// <summary>For a location point: the offender it belongs to.</summary>
    public string? ParentExternalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public CleanupStatus CleanupStatus { get; set; }
    public DateTime? CleanedAt { get; set; }
    public string? CleanupNote { get; set; }
}
