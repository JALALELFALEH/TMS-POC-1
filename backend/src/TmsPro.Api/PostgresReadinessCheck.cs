using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace TmsPro.Api;

public sealed class PostgresReadinessCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    private readonly Lock probeLock = new();
    private Task<HealthCheckResult>? activeProbe;

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        Task<HealthCheckResult> probe;
        lock (probeLock)
        {
            if (activeProbe is null || activeProbe.IsCompleted)
            {
                activeProbe = Task.Run(ProbeAsync);
            }

            probe = activeProbe;
        }

        try
        {
            // A Docker DNS lookup can outlast the driver's cancellation. Bound the caller's
            // wait and share the in-flight probe until it releases its connection resources.
            return await probe.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }

    private async Task<HealthCheckResult> ProbeAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            var result = await command.ExecuteScalarAsync(deadline.Token);
            return result is 1 ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
