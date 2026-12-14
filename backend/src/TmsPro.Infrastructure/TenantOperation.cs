using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace TmsPro.Infrastructure;

internal sealed class TenantOperation(NpgsqlDataSource dataSource, TenantContext tenant)
{
    internal async Task<TResult> ExecuteAsync<TResult>(
        Func<PocDbContext, CancellationToken, Task<TResult>> work, CancellationToken cancellationToken = default)
    {
        var tenantId = tenant.RequireTenant();
        var options = new DbContextOptionsBuilder<PocDbContext>().UseNpgsql(dataSource).Options;
        await using var db = new PocDbContext(options, tenant);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_catalog.set_config('app.tenant_id', {tenantId.ToString("D")}, true)", cancellationToken);

        // Validate the setting against the control plane on the same connection and transaction.
        await using var validation = db.Database.GetDbConnection().CreateCommand();
        validation.Transaction = transaction.GetDbTransaction();
        validation.CommandText = "SELECT tmspro.active_tenant_id()";
        if (!Equals(await validation.ExecuteScalarAsync(cancellationToken), tenantId))
        {
            throw new UnauthorizedAccessException("The trusted tenant is missing or inactive.");
        }

        var result = await work(db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
