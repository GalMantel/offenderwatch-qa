using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TestPlatform.Api.Data;
using TestPlatform.Api.Services;

namespace TestPlatform.Api.Tests;

/// <summary>
/// An in-memory SQLite database built with the REAL migrations, so the tests also prove the
/// schema can be created from scratch (TM-05). Lives as long as the test.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public TestDb()
    {
        connection.Open();
        using var db = NewContext();
        db.Database.Migrate();
    }

    public PlatformDbContext NewContext() =>
        new(new DbContextOptionsBuilder<PlatformDbContext>().UseSqlite(connection).Options);

    /// <summary>An environment and one finished run on it.</summary>
    public (int EnvironmentId, int RunId) SeedRun(string baseUrl = "https://app.test/AQApplication/Gal", RunStatus status = RunStatus.Completed)
    {
        using var db = NewContext();
        var now = DateTime.UtcNow;
        var env = db.Environments.FirstOrDefault() ?? db.Environments.Add(new TestEnvironment
            { Name = "Gal", BaseUrl = baseUrl, IsDefault = true, CreatedAt = now, UpdatedAt = now }).Entity;
        db.SaveChanges();
        var run = new Run
        {
            EnvironmentId = env.Id, EnvironmentName = env.Name, BaseUrl = baseUrl, Status = status,
            Trigger = RunTrigger.Manual, CreatedAt = now, StartedAt = now, FinishedAt = RunReporter.IsFinal(status) ? now : null,
        };
        db.Runs.Add(run);
        db.SaveChanges();
        return (env.Id, run.Id);
    }

    public void Dispose() => connection.Dispose();
}

/// <summary>
/// Stands in for the application under test: answers each request from a script and records
/// every request it receives, so a test can prove a request was NEVER sent.
/// </summary>
public sealed class FakeApp : HttpMessageHandler
{
    public List<(HttpMethod Method, string Path)> Requests { get; } = [];
    public Func<HttpMethod, string, (HttpStatusCode, string)> Answer { get; set; } = (_, _) => (HttpStatusCode.NoContent, "");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add((request.Method, path));
        var (status, body) = Answer(request.Method, path);
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    public TargetAppClient Client(params int[] protectedIds) =>
        new(new HttpClient(this), Options.Create(new CleanupOptions { ProtectedOffenderIds = protectedIds }));
}
