using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Data;
using TestPlatform.Api.Realtime;
using TestPlatform.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// --- Database (TM-05) -------------------------------------------------------------
// A relative SQLite path is resolved against the project folder, not the shell's
// current folder, so the API always opens the same database file.
var connection = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Platform") ?? "Data Source=database/platform.db");
if (!Path.IsPathRooted(connection.DataSource))
    connection.DataSource = Path.Combine(builder.Environment.ContentRootPath, connection.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(connection.DataSource)!);

builder.Services.AddDbContext<PlatformDbContext>(o => o.UseSqlite(connection.ToString()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RunReporter>();
builder.Services.AddScoped<EvidenceStore>();
builder.Services.AddSingleton<ArtifactPaths>();
builder.Services.AddSingleton<DefectRegister>();
builder.Services.AddScoped<HistoryService>();

// --- Test-data clean-up through the application's own API (TM-06) --------------------
builder.Services.Configure<CleanupOptions>(builder.Configuration.GetSection("Cleanup"));
builder.Services.AddHttpClient<TargetAppClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<TestDataCleaner>();

// --- Runs started by the platform + real-time progress (TM-02, TM-03) ----------------
builder.Services.Configure<RunnerOptions>(builder.Configuration.GetSection("Runner"));
builder.Services.AddSingleton<RunLauncher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RunLauncher>()); // kills children on shutdown
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IRunEvents, SignalRRunEvents>();

// --- Web API ----------------------------------------------------------------------
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new() { Title = "Test Management Platform API", Version = "v1" });
    var xml = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xml)) o.IncludeXmlComments(xml);
});

var clientOrigins = builder.Configuration.GetSection("Cors:ClientOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(clientOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

// Create or upgrade the database from the EF Core migrations on startup,
// so a clean machine needs no separate setup step.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.Migrate();
}
// A run this platform started that is still open after a restart has lost its process.
await RunLauncher.AbortOrphanedRunsAsync(app.Services);

// Refused requests and attempts to rewrite history are client errors (4xx), not crashes.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, title) = error switch
    {
        ApiException api => (api.StatusCode, api.Message),
        AppendOnlyViolationException => (StatusCodes.Status409Conflict, error.Message),
        _ => (StatusCodes.Status500InternalServerError, "Unexpected server error."),
    };
    context.Response.StatusCode = status;
    await Results.Problem(title: title, statusCode: status).ExecuteAsync(context);
}));

app.UseSwagger();
app.UseSwaggerUI();
app.UseCors();
app.MapControllers();
app.MapHub<RunHub>(RunHub.Path);
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();
