using System.ComponentModel.DataAnnotations;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Contracts;

public record EnvironmentDto(
    int Id, string Name, string BaseUrl, bool IsDefault, bool IsArchived,
    int RunCount, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static EnvironmentDto From(TestEnvironment e, int runCount) =>
        new(e.Id, e.Name, e.BaseUrl, e.IsDefault, e.IsArchived, runCount, e.CreatedAt, e.UpdatedAt);
}

public class EnvironmentRequest
{
    /// <summary>Display name, e.g. "Staging". Unique among active environments.</summary>
    [Required, StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = "";

    /// <summary>Absolute http(s) base URL of the application under test.</summary>
    [Required, StringLength(500)]
    public string BaseUrl { get; set; } = "";

    /// <summary>Make this the default environment for new runs.</summary>
    public bool IsDefault { get; set; }
}
