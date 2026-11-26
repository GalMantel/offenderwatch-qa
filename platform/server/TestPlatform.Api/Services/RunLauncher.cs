using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Services;

public class RunnerOptions
{
    /// <summary>Folder of the test suite (pytest's working directory). Relative to the API project.</summary>
    public string WorkingDirectory { get; set; } = "../../../automation";
    /// <summary>Python interpreter. Relative to WorkingDirectory, or a name on PATH.</summary>
    public string Python { get; set; } = ".venv/Scripts/python.exe";
    /// <summary>URL the plugin reports back to. Empty: this API's own listening address.</summary>
    public string? PlatformUrl { get; set; }
    /// <summary>
    /// Markers a user may pick, so no free-form arguments reach the command line.
    /// No default here: configuration binding appends to an initialized array instead of replacing it.
    /// </summary>
    public string[] AllowedMarkers { get; set; } = [];
}

/// <summary>
/// Starts the suite as a child process (TM-02), watches it, and stops it.
/// The child reports its own progress through the reporting API (push model); this class only
/// owns the process: its console output, its exit, and killing it.
///
/// Rules:
///  - One platform-started run at a time. The suite writes shared report files and some tests
///    compare global totals before/after an action, so two runs would disturb each other.
///  - Stop kills the whole process tree (pytest + browser), waits for it to exit, then ends the
///    run as Stopped; scenarios that never finished become NotRun.
///  - If pytest exits without having reported the end of the run, the run becomes Aborted.
///  - On shutdown the platform kills its children; at startup, runs left open by a crash are
///    marked Aborted (<see cref="AbortOrphanedRunsAsync"/>).
/// </summary>
public class RunLauncher(
    IServiceScopeFactory scopes,
    IOptions<RunnerOptions> options,
    IWebHostEnvironment host,
    IServer server,
    IRunEvents events,
    ArtifactPaths paths,
    ILogger<RunLauncher> log) : IHostedService
{
    private readonly ConcurrentDictionary<int, ActiveRun> active = new();
    private readonly SemaphoreSlim launchGate = new(1, 1);

    private sealed class ActiveRun(int runId, Process process)
    {
        public int RunId { get; } = runId;
        public Process Process { get; } = process;
        public Channel<string> Console { get; } = Channel.CreateUnbounded<string>(new() { SingleReader = true });
        public volatile bool StopRequested;
        public Task Finished { get; set; } = Task.CompletedTask;
    }

    public bool IsActive(int runId) => active.ContainsKey(runId);

    public async Task<RunSummaryDto> LaunchAsync(LaunchRunRequest request)
    {
        var opts = options.Value;
        if (request.Marker is not null && !opts.AllowedMarkers.Contains(request.Marker))
            throw ApiException.BadRequest($"Marker must be one of: {string.Join(", ", opts.AllowedMarkers)}.");

        var workDir = Path.GetFullPath(Path.Combine(host.ContentRootPath, opts.WorkingDirectory));
        if (!File.Exists(Path.Combine(workDir, "pytest.ini")))
            throw new ApiException(StatusCodes.Status503ServiceUnavailable,
                $"Test suite not found: no pytest.ini in {workDir} (setting Runner:WorkingDirectory).");
        var python = opts.Python.Contains('/') || opts.Python.Contains('\\')
            ? Path.GetFullPath(Path.Combine(workDir, opts.Python))
            : opts.Python;
        if (python != opts.Python && !File.Exists(python))
            throw new ApiException(StatusCodes.Status503ServiceUnavailable,
                $"Python not found at {python} (setting Runner:Python). Create the suite's virtual environment first.");

        await launchGate.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            await WaitForEndedRunsAsync(scope.ServiceProvider.GetRequiredService<PlatformDbContext>());
            if (!active.IsEmpty)
                throw ApiException.Conflict($"Run {active.Keys.First()} is still executing. Stop it or wait for it to finish.");

            var reporter = scope.ServiceProvider.GetRequiredService<RunReporter>();
            var run = await reporter.CreateRunAsync(new CreateRunRequest
            {
                EnvironmentId = request.EnvironmentId, Trigger = RunTrigger.Manual, Runner = "pytest",
            });

            var start = new ProcessStartInfo(python)
            {
                WorkingDirectory = workDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            // ArgumentList, never a command string: values are passed as-is, nothing is shell-parsed.
            start.ArgumentList.Add("-m");
            start.ArgumentList.Add("pytest");
            start.ArgumentList.Add("--base-url");
            start.ArgumentList.Add(run.BaseUrl); // the URL recorded on the run is the URL tested (TM-01)
            if (request.Marker is not null)
            {
                start.ArgumentList.Add("-m");
                start.ArgumentList.Add(request.Marker);
            }
            start.Environment["PLATFORM_URL"] = PlatformUrl();
            start.Environment["PLATFORM_RUN_ID"] = run.Id.ToString();
            start.Environment["PYTHONUNBUFFERED"] = "1";
            start.Environment["PYTHONIOENCODING"] = "utf-8";

            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            var activeRun = new ActiveRun(run.Id, process);
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) activeRun.Console.Writer.TryWrite(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) activeRun.Console.Writer.TryWrite(e.Data); };

            try
            {
                process.Start();
            }
            catch (Exception error)
            {
                return await reporter.FinishRunAsync(run.Id, RunStatus.Aborted, $"pytest could not be started: {error.Message}");
            }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            active[run.Id] = activeRun;
            log.LogInformation("Run {RunId}: started pytest (pid {Pid}) against {Url}", run.Id, process.Id, run.BaseUrl);

            activeRun.Finished = Task.WhenAll(PumpConsoleAsync(activeRun), MonitorExitAsync(activeRun));
            return run;
        }
        finally
        {
            launchGate.Release();
        }
    }

    /// <summary>
    /// Stops a run. For a run this platform started: kill the process tree and wait for it.
    /// For a run pushed by an external runner there is no process to kill; the run is closed,
    /// so a runner that died without reporting the end does not stay "Running" forever.
    /// </summary>
    public async Task<RunSummaryDto> StopRunAsync(int runId)
    {
        if (active.TryGetValue(runId, out var activeRun))
        {
            activeRun.StopRequested = true;
            Kill(activeRun);
            // Wait for the exit monitor, not for the Process object: the monitor disposes the
            // process as soon as it exits, which can be within milliseconds of the kill.
            await activeRun.Finished.WaitAsync(TimeSpan.FromSeconds(20));
            log.LogInformation("Run {RunId}: stopped by user, process tree killed", runId);
        }

        using var scope = scopes.CreateScope();
        var reporter = scope.ServiceProvider.GetRequiredService<RunReporter>();
        try
        {
            return await reporter.FinishRunAsync(runId, RunStatus.Stopped, "Stopped by user.");
        }
        catch (ApiException e) when (e.StatusCode == StatusCodes.Status409Conflict)
        {
            // It finished on its own a moment before the stop: report the run as it ended.
            return (await reporter.GetRunDetailAsync(runId)).Run;
        }
    }

    /// <summary>Console lines are written to console.log and broadcast, one at a time, in order.</summary>
    private async Task PumpConsoleAsync(ActiveRun run)
    {
        var file = paths.ConsoleLog(run.RunId);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await using var writer = new StreamWriter(file, append: false, Encoding.UTF8);
        await foreach (var line in run.Console.Reader.ReadAllAsync())
        {
            await writer.WriteLineAsync(line);
            await writer.FlushAsync();
            try
            {
                await events.ConsoleAsync(run.RunId, line);
            }
            catch (Exception error)
            {
                log.LogDebug(error, "Run {RunId}: console broadcast failed", run.RunId);
            }
        }
    }

    private async Task MonitorExitAsync(ActiveRun run)
    {
        try
        {
            await run.Process.WaitForExitAsync(); // also waits until stdout/stderr are fully read
            var exitCode = run.Process.ExitCode;
            run.Console.Writer.TryComplete();
            log.LogInformation("Run {RunId}: pytest exited with code {Code}", run.RunId, exitCode);
            if (run.StopRequested) return; // StopRunAsync (or shutdown) ends the run

            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var status = await db.Runs.Where(r => r.Id == run.RunId).Select(r => r.Status).SingleAsync();
            if (RunReporter.IsFinal(status)) return; // the plugin reported the end: normal case

            // pytest is gone, but nobody reported the end of the run: it crashed or was killed.
            var reporter = scope.ServiceProvider.GetRequiredService<RunReporter>();
            await reporter.FinishRunAsync(run.RunId, RunStatus.Aborted,
                $"pytest exited with code {exitCode} without reporting the end of the run.");
        }
        catch (Exception error)
        {
            log.LogError(error, "Run {RunId}: failed to record the end of the process", run.RunId);
        }
        finally
        {
            active.TryRemove(run.RunId, out _);
            run.Process.Dispose();
        }
    }

    /// <summary>
    /// At startup: a run the platform started that is still open has lost its process (the API
    /// crashed or was killed). Runs pushed by external runners (trigger Api) are left alone.
    /// </summary>
    public static async Task AbortOrphanedRunsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var reporter = scope.ServiceProvider.GetRequiredService<RunReporter>();
        var orphans = await db.Runs
            .Where(r => r.Trigger != RunTrigger.Api &&
                        (r.Status == RunStatus.Queued || r.Status == RunStatus.Running))
            .Select(r => r.Id).ToListAsync();
        foreach (var id in orphans)
            await reporter.FinishRunAsync(id, RunStatus.Aborted,
                "The platform restarted while this run was executing; its process was lost.");
    }

    private string PlatformUrl()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.PlatformUrl)) return options.Value.PlatformUrl!;
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses
                          .FirstOrDefault(a => a.StartsWith("http://")) ??
                      server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault() ??
                      throw new InvalidOperationException("Cannot tell the API's own address; set Runner:PlatformUrl.");
        // A wildcard binding (http://+:5080, http://[::]:5080) is reachable on localhost.
        return new Uri(address.Replace("://+", "://localhost").Replace("://*", "://localhost")
            .Replace("://[::]", "://localhost").Replace("://0.0.0.0", "://localhost")).GetLeftPart(UriPartial.Authority);
    }

    /// <summary>
    /// pytest reports the end of the run a moment before its process exits (it still writes its
    /// reports). A run that has already ended in the database is given a few seconds to exit, so
    /// "Start" right after a run completes does not fail with "still executing".
    /// </summary>
    private async Task WaitForEndedRunsAsync(PlatformDbContext db)
    {
        foreach (var run in active.Values.ToList())
        {
            var status = await db.Runs.Where(r => r.Id == run.RunId).Select(r => r.Status).SingleAsync();
            if (!RunReporter.IsFinal(status)) continue;
            try
            {
                await run.Finished.WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException)
            {
                log.LogWarning("Run {RunId}: ended, but pytest has not exited after 15 s; killing it", run.RunId);
                run.StopRequested = true;
                Kill(run);
                await run.Finished.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    /// <summary>Kills pytest and everything it started (the browser). Harmless if it already exited.</summary>
    private void Kill(ActiveRun run)
    {
        try
        {
            run.Process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException)
        {
            // Already exited on its own.
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>On shutdown: kill running suites and record why, so no pytest outlives the platform.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var run in active.Values.ToList())
        {
            run.StopRequested = true;
            Kill(run);
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RunReporter>()
                    .FinishRunAsync(run.RunId, RunStatus.Aborted, "The platform shut down while this run was executing.");
            }
            catch (Exception error)
            {
                log.LogWarning(error, "Run {RunId}: could not record the shutdown", run.RunId);
            }
        }
    }
}
