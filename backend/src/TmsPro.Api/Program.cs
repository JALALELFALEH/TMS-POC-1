using Microsoft.Extensions.Diagnostics.HealthChecks;
using TmsPro.Api;
using TmsPro.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var runtimePassword = builder.Configuration["PocDatabase:RuntimePassword"];
if (string.IsNullOrWhiteSpace(runtimePassword) || runtimePassword.Length < 32)
{
    throw new InvalidOperationException("Configure PocDatabase:RuntimePassword with a strong local password.");
}

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.UseUtcTimestamp = true);
builder.Services.AddProblemDetails();
builder.Services.AddPocPostgres(runtimePassword);
builder.Services.AddSingleton<PostgresReadinessCheck>();
builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessCheck>("postgres", timeout: TimeSpan.FromSeconds(3));

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health/live", () => TypedResults.Ok(new HealthResponse("healthy")));

app.MapGet("/health/ready", async (
    HealthCheckService healthChecks, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var report = await healthChecks.CheckHealthAsync(cancellationToken);
    var healthy = report.Status == HealthStatus.Healthy;
    httpContext.Response.Headers.CacheControl = "no-store";
    return TypedResults.Json(
        new HealthResponse(healthy ? "healthy" : "unhealthy"),
        statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
})
    .Produces<HealthResponse>(StatusCodes.Status200OK)
    .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

app.MapGet("/api/v1/system/status", () => TypedResults.Ok(new SystemStatus("TMS-PRO POC-01", "ok")));

app.Run();

internal sealed record HealthResponse(string Status);
internal sealed record SystemStatus(string Service, string Status);
