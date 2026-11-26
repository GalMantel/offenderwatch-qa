using System.ComponentModel.DataAnnotations;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Contracts;

public class RegisterTestDataRequest
{
    [Required] public TestDataKind? Kind { get; set; }
    /// <summary>Id the application under test gave the record.</summary>
    [Required, StringLength(100, MinimumLength = 1)] public string ExternalId { get; set; } = "";
    /// <summary>For a location point: the offender it belongs to.</summary>
    [StringLength(100)] public string? ParentExternalId { get; set; }
    /// <summary>The scenario that created it (runner id). Omit for data created outside a scenario.</summary>
    [StringLength(500)] public string? ScenarioExternalId { get; set; }
}

public class CleanRequest
{
    [Required] public int? EnvironmentId { get; set; }
}

/// <summary>What one clean-up did: how many records it processed and where each ended.</summary>
public record CleanupReportDto(
    int EnvironmentId, string EnvironmentName, int Processed,
    int Deleted, int AlreadyGone, int Blocked, int Failed);

public record TestDataDto(
    int Id, int RunId, int EnvironmentId, string EnvironmentName, string BaseUrl,
    int? TestCaseId, string? ScenarioName,
    TestDataKind Kind, string ExternalId, string? ParentExternalId,
    DateTime CreatedAt, CleanupStatus CleanupStatus, DateTime? CleanedAt, string? CleanupNote);
