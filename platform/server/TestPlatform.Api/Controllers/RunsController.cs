using Microsoft.AspNetCore.Mvc;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Controllers;

/// <summary>
/// Runs (TM-02) and the reporting contract a runner uses while it executes (§5.2, push model).
/// Order of calls: create → start → scenarios (collected) → for each scenario: started, finished
/// (+ evidence) → finish. Scenarios are addressed by the runner's own id (externalId).
/// </summary>
[ApiController]
[Route("api/runs")]
[Produces("application/json")]
public class RunsController(RunReporter reporter, RunLauncher launcher, ArtifactPaths paths) : ControllerBase
{
    /// <summary>
    /// Start the test suite from the platform against an environment (TM-02). Returns at once
    /// (202) with the queued run; progress then streams over SignalR (/hubs/runs).
    /// </summary>
    [HttpPost("launch")]
    [ProducesResponseType<RunSummaryDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RunSummaryDto>> Launch(LaunchRunRequest request)
    {
        var run = await launcher.LaunchAsync(request);
        return AcceptedAtAction(nameof(Get), new { id = run.Id }, run);
    }

    /// <summary>
    /// Stop a run mid-way. A run the platform started has its process tree killed; scenarios that
    /// never finished become NotRun. Results already reported stay as they are.
    /// </summary>
    [HttpPost("{id:int}/stop")]
    [ProducesResponseType<RunSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<RunSummaryDto> Stop(int id) => launcher.StopRunAsync(id);

    /// <summary>The full console output of a run the platform started (text). Grows while it runs.</summary>
    [HttpGet("{id:int}/console")]
    [Produces("text/plain")]
    public async Task<IActionResult> Console(int id)
    {
        await reporter.GetRunDetailAsync(id); // 404 for an unknown run
        var file = paths.ConsoleLog(id);
        if (!System.IO.File.Exists(file)) return Content("", "text/plain");
        // The launcher may still be writing: open shared.
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return Content(await reader.ReadToEndAsync(), "text/plain; charset=utf-8");
    }

    /// <summary>List runs, newest first.</summary>
    [HttpGet]
    public Task<IReadOnlyList<RunSummaryDto>> List(int? environmentId = null, int limit = 100) =>
        reporter.ListRunsAsync(environmentId, limit);

    /// <summary>
    /// B-02: compare two runs. head = the run to judge; base = the reference (default: the previous
    /// run on the same environment). Lists what regressed, recovered, is new or missing, and the totals.
    /// </summary>
    [HttpGet("compare")]
    [ProducesResponseType<RunComparisonDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<RunComparisonDto> Compare(int head, int? @base = null) => reporter.CompareAsync(head, @base);

    /// <summary>One run with every scenario result and its evidence.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<RunDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<RunDetailDto> Get(int id) => reporter.GetRunDetailAsync(id);

    /// <summary>Create a queued run against an environment (default if omitted).</summary>
    [HttpPost]
    [ProducesResponseType<RunSummaryDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<RunSummaryDto>> Create(CreateRunRequest request)
    {
        var run = await reporter.CreateRunAsync(request);
        return CreatedAtAction(nameof(Get), new { id = run.Id }, run);
    }

    /// <summary>The runner has started: Queued → Running.</summary>
    [HttpPost("{id:int}/start")]
    public Task<RunSummaryDto> Start(int id, StartRunRequest request) => reporter.StartRunAsync(id, request);

    /// <summary>The scenarios the runner collected. Each becomes Queued.</summary>
    [HttpPost("{id:int}/scenarios")]
    public Task<IReadOnlyList<ResultDto>> Collected(int id, ScenariosCollectedRequest request) =>
        reporter.ScenariosCollectedAsync(id, request);

    /// <summary>A scenario began executing: Queued → Running.</summary>
    [HttpPost("{id:int}/scenarios/started")]
    public Task<ResultDto> Started(int id, ScenarioStartedRequest request) => reporter.ScenarioStartedAsync(id, request);

    /// <summary>
    /// A scenario finished. The result is frozen from now on. Evidence can still be attached
    /// (POST /api/results/{resultId}/evidence) until the run finishes.
    /// </summary>
    [HttpPost("{id:int}/scenarios/finished")]
    public Task<ResultDto> Finished(int id, ScenarioFinishedRequest request) => reporter.ScenarioFinishedAsync(id, request);

    /// <summary>End the run. Unfinished scenarios become NotRun; totals are stored.</summary>
    [HttpPost("{id:int}/finish")]
    public Task<RunSummaryDto> Finish(int id, FinishRunRequest request) =>
        reporter.FinishRunAsync(id, request.Status!.Value, request.Reason);
}
