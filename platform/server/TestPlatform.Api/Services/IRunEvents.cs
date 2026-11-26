using TestPlatform.Api.Contracts;

namespace TestPlatform.Api.Services;

/// <summary>
/// Notified after every change is saved, so the database is always the source of truth.
/// Implemented with SignalR (Realtime/RunHub.cs, TM-03).
/// </summary>
public interface IRunEvents
{
    Task RunChangedAsync(RunSummaryDto run);
    Task ResultChangedAsync(ResultDto result);
    /// <summary>One line of the runner's console output, for runs the platform started.</summary>
    Task ConsoleAsync(int runId, string line);
}
