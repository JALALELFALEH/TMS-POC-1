using Microsoft.EntityFrameworkCore;

namespace TmsPro.Infrastructure.Access;

internal static class AccessScope
{
    internal static Task SetActor(AccessDb db, Guid actor, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_catalog.set_config('app.actor_id', {actor.ToString("D")}, true)", token);

    internal static Task SetTenant(AccessDb db, Guid tenant, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_catalog.set_config('app.tenant_id', {tenant.ToString("D")}, true)", token);

    internal static Task LockTenant(AccessDb db, Guid tenant, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended({tenant.ToString("D")}, 2712))", token);
}
