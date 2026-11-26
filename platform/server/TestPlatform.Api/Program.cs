using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TestPlatform.Api.Data;

var builder = WebApplication.CreateBuilder(args);

// --- Database (TM-05) -------------------------------------------------------------
// A relative SQLite path is resolved against the project folder, not the shell's
// current folder, so the API always opens the same database file.
var connection = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Platform") ?? "Data Source=data/platform.db");
if (!Path.IsPathRooted(connection.DataSource))
    connection.DataSource = Path.Combine(builder.Environment.ContentRootPath, connection.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(connection.DataSource)!);

builder.Services.AddDbContext<PlatformDbContext>(o => o.UseSqlite(connection.ToString()));
builder.Services.AddSingleton(TimeProvider.System);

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

// An attempt to rewrite history is a client error (409), not a server crash.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, title) = error is AppendOnlyViolationException
        ? (StatusCodes.Status409Conflict, error.Message)
        : (StatusCodes.Status500InternalServerError, "Unexpected server error.");
    context.Response.StatusCode = status;
    await Results.Problem(title: title, statusCode: status).ExecuteAsync(context);
}));

app.UseSwagger();
app.UseSwaggerUI();
app.UseCors();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();
