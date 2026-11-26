using Microsoft.AspNetCore.SignalR;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Realtime;

/// <summary>
/// TM-03: live run progress over SignalR, at /hubs/runs.
///
/// Client → server:  WatchRuns()          every run's summary changes (runs list, dashboard)
///                   WatchRun(runId)      one run: its results and console output
///                   UnwatchRun(runId)
/// Server → client:  runChanged(RunSummaryDto)
///                   resultChanged(ResultDto)
///                   console({ runId, line })
///
/// Every message carries the FULL current state of a run or result, never a delta, so a client
/// can apply messages in any number and recover from a missed one. After a reconnect the client
/// re-joins its groups and reloads the snapshot over REST (GET /api/runs/{id}); the database,
/// not the hub, is the source of truth.
/// </summary>
public class RunHub : Hub
{
    public const string Path = "/hubs/runs";
    public const string AllRuns = "runs";
    public static string RunGroup(int runId) => $"run-{runId}";

    public Task WatchRuns() => Groups.AddToGroupAsync(Context.ConnectionId, AllRuns);
    public Task WatchRun(int runId) => Groups.AddToGroupAsync(Context.ConnectionId, RunGroup(runId));
    public Task UnwatchRun(int runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, RunGroup(runId));
}

/// <summary>Publishes saved changes to the hub. Called by RunReporter after each SaveChanges.</summary>
public class SignalRRunEvents(IHubContext<RunHub> hub) : IRunEvents
{
    public async Task RunChangedAsync(RunSummaryDto run)
    {
        await hub.Clients.Group(RunHub.AllRuns).SendAsync("runChanged", run);
        await hub.Clients.Group(RunHub.RunGroup(run.Id)).SendAsync("runChanged", run);
    }

    public Task ResultChangedAsync(ResultDto result) =>
        hub.Clients.Group(RunHub.RunGroup(result.RunId)).SendAsync("resultChanged", result);

    public Task ConsoleAsync(int runId, string line) =>
        hub.Clients.Group(RunHub.RunGroup(runId)).SendAsync("console", new { runId, line });
}
