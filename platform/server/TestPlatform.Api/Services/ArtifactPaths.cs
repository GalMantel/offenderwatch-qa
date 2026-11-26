namespace TestPlatform.Api.Services;

/// <summary>Where files on disk live: evidence and each run's console log.</summary>
public class ArtifactPaths(IConfiguration config, IWebHostEnvironment host)
{
    public string Root { get; } = Path.GetFullPath(
        Path.Combine(host.ContentRootPath, config["Storage:ArtifactsPath"] ?? "artifacts"));

    /// <summary>The full pytest console output of a run started by the platform.</summary>
    public string ConsoleLog(int runId) => Path.Combine(Root, runId.ToString(), "console.log");
}
