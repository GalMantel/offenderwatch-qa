using TestPlatform.Api.Contracts;

namespace TestPlatform.Api.Services;

/// <summary>
/// Notified after every change is saved, so the database is always the source of truth.
/// Step 4 implements it with SignalR (TM-03); until then nothing listens.
/// </summary>
public interface IRunEvents
{
    Task RunChangedAsync(RunSummaryDto run);
    Task ResultChangedAsync(ResultDto result);
}

public class NoRunEvents : IRunEvents
{
    public Task RunChangedAsync(RunSummaryDto run) => Task.CompletedTask;
    public Task ResultChangedAsync(ResultDto result) => Task.CompletedTask;
}
