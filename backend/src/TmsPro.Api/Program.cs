using Microsoft.Extensions.Diagnostics.HealthChecks;
using TmsPro.Api;
using TmsPro.Api.Access;
using TmsPro.Api.Customers;
using TmsPro.Api.Features;
using TmsPro.Api.Invoices;
using TmsPro.Api.Payments;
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
var database = builder.Configuration["PocDatabase:Name"] ?? "tmspro_poc01";
if (database != "tmspro_poc01" &&
    !(builder.Environment.IsDevelopment() && database is "tmspro_poc01_p2_test" or "tmspro_poc01_p3_test" or "tmspro_poc01_p4a_test" or "tmspro_poc01_p4b_test" or "tmspro_poc01_p5a_test"))
{
    throw new InvalidOperationException("Database must be the primary POC or its isolated development test database.");
}
builder.Services.AddPocPostgres(runtimePassword, database);
builder.AddAccess();
builder.AddFeatures();
builder.Services.AddScoped<InvoiceOperations>();
builder.Services.AddScoped<PaymentOperations>();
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
app.UseAccess();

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
app.MapAccessEndpoints();
app.MapFeatureEndpoints();
app.MapCustomerEndpoints();
app.MapInvoiceEndpoints();
app.MapPaymentEndpoints();

app.Run();

internal sealed record HealthResponse(string Status);
internal sealed record SystemStatus(string Service, string Status);
