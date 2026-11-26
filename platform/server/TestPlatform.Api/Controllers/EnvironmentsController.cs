using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Contracts;
using TestPlatform.Api.Data;

namespace TestPlatform.Api.Controllers;

/// <summary>
/// TM-01: target environments are managed here, never hard-coded.
/// A run records the environment it used (see Run.EnvironmentName / Run.BaseUrl).
/// </summary>
[ApiController]
[Route("api/environments")]
[Produces("application/json")]
public class EnvironmentsController(PlatformDbContext db, TimeProvider clock) : ControllerBase
{
    /// <summary>List environments. Archived ones are hidden unless includeArchived=true.</summary>
    [HttpGet]
    public async Task<IEnumerable<EnvironmentDto>> List(bool includeArchived = false)
    {
        var rows = await db.Environments
            .Where(e => includeArchived || !e.IsArchived)
            .OrderByDescending(e => e.IsDefault).ThenBy(e => e.Name)
            .Select(e => new { Env = e, RunCount = e.Runs.Count })
            .ToListAsync();
        return rows.Select(r => EnvironmentDto.From(r.Env, r.RunCount));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<EnvironmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<EnvironmentDto>> Get(int id)
    {
        var row = await db.Environments.Where(e => e.Id == id)
            .Select(e => new { Env = e, RunCount = e.Runs.Count }).SingleOrDefaultAsync();
        return row is null ? NotFound() : EnvironmentDto.From(row.Env, row.RunCount);
    }

    /// <summary>Create an environment. The first active environment becomes the default.</summary>
    [HttpPost]
    [ProducesResponseType<EnvironmentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EnvironmentDto>> Create(EnvironmentRequest request)
    {
        var (name, baseUrl) = await ValidateAsync(request, excludeId: null);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var now = clock.GetUtcNow().UtcDateTime;
        var env = new TestEnvironment { Name = name, BaseUrl = baseUrl, CreatedAt = now, UpdatedAt = now };
        db.Environments.Add(env);
        await db.SaveChangesAsync();

        var hasDefault = await db.Environments.AnyAsync(e => e.IsDefault);
        if (request.IsDefault || !hasDefault) await MakeDefaultAsync(env);

        return CreatedAtAction(nameof(Get), new { id = env.Id }, EnvironmentDto.From(env, 0));
    }

    /// <summary>Edit name, URL or default flag. Past runs keep the URL they actually used.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<EnvironmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EnvironmentDto>> Update(int id, EnvironmentRequest request)
    {
        var env = await db.Environments.FindAsync(id);
        if (env is null) return NotFound();
        if (env.IsArchived) return Problem("An archived environment cannot be edited.", statusCode: 409);

        var (name, baseUrl) = await ValidateAsync(request, excludeId: id);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        env.Name = name;
        env.BaseUrl = baseUrl;
        env.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();
        if (request.IsDefault && !env.IsDefault) await MakeDefaultAsync(env);

        return EnvironmentDto.From(env, await db.Runs.CountAsync(r => r.EnvironmentId == id));
    }

    /// <summary>Mark an environment as the default for new runs.</summary>
    [HttpPost("{id:int}/default")]
    [ProducesResponseType<EnvironmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EnvironmentDto>> SetDefault(int id)
    {
        var env = await db.Environments.FindAsync(id);
        if (env is null) return NotFound();
        if (env.IsArchived) return Problem("An archived environment cannot be the default.", statusCode: 409);

        await MakeDefaultAsync(env);
        return EnvironmentDto.From(env, await db.Runs.CountAsync(r => r.EnvironmentId == id));
    }

    /// <summary>
    /// Delete an environment. If it has no runs it is removed (204). If it has runs it is
    /// archived instead (200 with the archived environment), so their history stays intact.
    /// </summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<EnvironmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(int id)
    {
        var env = await db.Environments.FindAsync(id);
        if (env is null) return NotFound();

        var runCount = await db.Runs.CountAsync(r => r.EnvironmentId == id);
        if (runCount == 0)
        {
            db.Environments.Remove(env);
            await db.SaveChangesAsync();
            return NoContent();
        }

        env.IsArchived = true;
        env.IsDefault = false;
        env.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();
        return Ok(EnvironmentDto.From(env, runCount));
    }

    /// <summary>Validates the request into ModelState and returns the normalized values.</summary>
    private async Task<(string Name, string BaseUrl)> ValidateAsync(EnvironmentRequest request, int? excludeId)
    {
        var name = request.Name.Trim();
        var baseUrl = request.BaseUrl.Trim().TrimEnd('/');

        if (name.Length == 0)
            ModelState.AddModelError(nameof(request.Name), "Name is required.");

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ModelState.AddModelError(nameof(request.BaseUrl), "Base URL must be an absolute http or https URL.");
        }

        // Name is NOCASE in the database, so this comparison is case-insensitive.
        if (name.Length > 0 && await db.Environments.AnyAsync(e =>
                !e.IsArchived && e.Name == name && (excludeId == null || e.Id != excludeId)))
        {
            ModelState.AddModelError(nameof(request.Name), $"An environment named '{name}' already exists.");
        }

        return (name, baseUrl);
    }

    /// <summary>
    /// Clears the old default before setting the new one, in one transaction, because the
    /// database allows only one row with IsDefault = 1 at any moment.
    /// </summary>
    private async Task MakeDefaultAsync(TestEnvironment env)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var other in await db.Environments.Where(e => e.IsDefault && e.Id != env.Id).ToListAsync())
        {
            other.IsDefault = false;
            other.UpdatedAt = now;
        }
        await db.SaveChangesAsync();

        env.IsDefault = true;
        env.UpdatedAt = now;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
