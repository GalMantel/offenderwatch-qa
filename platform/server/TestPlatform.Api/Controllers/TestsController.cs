using Microsoft.AspNetCore.Mvc;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Controllers;

/// <summary>TM-04: every test and its results across all runs.</summary>
[ApiController]
[Route("api/tests")]
[Produces("application/json")]
public class TestsController(HistoryService history) : ControllerBase
{
    /// <summary>All tests with their current state (latest outcome, streak) on each environment.</summary>
    [HttpGet]
    public Task<IReadOnlyList<TestSummaryDto>> List(int? environmentId = null) => history.ListTestsAsync(environmentId);

    /// <summary>
    /// One test's results across all runs, oldest → newest, per environment, with every
    /// regression / recovery marked and the current streak ("failing since", "last passed").
    /// </summary>
    [HttpGet("{id:int}/history")]
    [ProducesResponseType<TestHistoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<TestHistoryDto> History(int id, int? environmentId = null) => history.GetHistoryAsync(id, environmentId);
}

/// <summary>TM-07: the landing page's data.</summary>
[ApiController]
[Route("api/dashboard")]
[Produces("application/json")]
public class DashboardController(HistoryService history) : ControllerBase
{
    /// <summary>
    /// Latest run and go / no-go verdict per environment, the pass-rate trend across runs, and the
    /// tests that are failing now, longest-failing first.
    /// </summary>
    [HttpGet]
    public Task<DashboardDto> Get(int trendLimit = 30) => history.GetDashboardAsync(Math.Clamp(trendLimit, 1, 200));
}
