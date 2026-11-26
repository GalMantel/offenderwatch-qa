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
public class RunsController(RunReporter reporter) : ControllerBase
{
    /// <summary>List runs, newest first.</summary>
    [HttpGet]
    public Task<IReadOnlyList<RunSummaryDto>> List(int? environmentId = null, int limit = 100) =>
        reporter.ListRunsAsync(environmentId, limit);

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
    public Task<RunSummaryDto> Finish(int id, FinishRunRequest request) => reporter.FinishRunAsync(id, request.Status!.Value);
}
