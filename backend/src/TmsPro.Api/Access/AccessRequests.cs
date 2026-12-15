using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TmsPro.Infrastructure;
using TmsPro.Infrastructure.Access;

namespace TmsPro.Api.Access;

internal sealed record TenantChoice(Guid Id, string Name);
internal sealed record VerifiedAccess(
    Guid UserId, Guid SessionId, bool PlatformAdministrator, TenantChoice? Tenant,
    IReadOnlySet<string> Permissions)
{
    internal TenantContext Context { get; } = new(Tenant?.Id);
}

internal sealed class AccessProblem(int status, string message, Guid? target = null) : Exception(message)
{
    internal int Status { get; } = status;
    internal Guid? Target { get; } = target;
}

internal sealed class AccessRequests(AccessDb db)
{
    internal async Task<VerifiedAccess?> Resolve(HttpContext http)
    {
        var session = http.Features.Get<AuthenticationSession>();
        if (session is null)
        {
            return null;
        }

        var token = http.RequestAborted;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccessScope.SetActor(db, session.UserId, token);
        var platform = await db.PlatformAdministrators.AnyAsync(item => item.UserId == session.UserId, token);
        TenantChoice? tenant = null;
        HashSet<string> permissions = [];
        if (session.TenantId is Guid tenantId)
        {
            tenant = await ActiveMemberships(session.UserId).Where(item => item.TenantId == tenantId)
                .Select(item => new TenantChoice(item.TenantId, AccessDb.MemberTenantName(item.TenantId)!))
                .SingleOrDefaultAsync(token);
            if (tenant is not null)
            {
                await AccessScope.SetTenant(db, tenantId, token);
                permissions = await EffectivePermissions(tenantId, session.UserId, token);
            }
        }
        await transaction.CommitAsync(token);
        return new VerifiedAccess(session.UserId, session.Id, platform, tenant, permissions);
    }

    internal IQueryable<TenantMembership> ActiveMemberships(Guid actor) =>
        db.Memberships.AsNoTracking()
            .Where(item => item.UserId == actor && item.IsActive && AccessDb.MemberTenantName(item.TenantId) != null);

    internal IQueryable<TenantChoice> ActiveTenants(Guid actor) =>
        ActiveMemberships(actor).OrderBy(item => AccessDb.MemberTenantName(item.TenantId))
            .Select(item => new TenantChoice(item.TenantId, AccessDb.MemberTenantName(item.TenantId)!));

    internal async Task<HashSet<string>> EffectivePermissions(Guid tenantId, Guid actor, CancellationToken token)
    {
        var grants = await (from assignment in db.UserRoles
                            join permission in db.RolePermissions
                                on new { assignment.TenantId, assignment.RoleId } equals new { permission.TenantId, permission.RoleId }
                            where assignment.TenantId == tenantId && assignment.UserId == actor
                            select permission.PermissionCode).Distinct().ToListAsync(token);
        return grants.ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<T> InTenant<T>(HttpContext http, string? permission, bool write,
        Func<VerifiedAccess, Guid, HashSet<string>, CancellationToken, Task<T>> work, bool sharedTenantLock = false)
    {
        var scope = Require(http);
        if (scope.Tenant is null)
        {
            throw new AccessProblem(403, "An active tenant membership is required.");
        }
        var tenant = scope.Context.RequireTenant();
        var token = http.RequestAborted;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (write && sharedTenantLock)
        {
            // Allow independent postings, but exclude tenant grant and membership changes.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_catalog.pg_advisory_xact_lock_shared(pg_catalog.hashtextextended({tenant.ToString("D")}, 2712))", token);
        }
        else if (write)
        {
            await AccessScope.LockTenant(db, tenant, token);
        }
        await AccessScope.SetActor(db, scope.UserId, token);
        if (!await ActiveMemberships(scope.UserId).AnyAsync(item => item.TenantId == tenant, token))
        {
            throw new AccessProblem(403, "Tenant membership is not active.");
        }
        await AccessScope.SetTenant(db, tenant, token);
        var effective = await EffectivePermissions(tenant, scope.UserId, token);
        if (permission is not null && !effective.Contains(permission))
        {
            throw new AccessProblem(403, "Insufficient permission.");
        }
        var result = await work(scope, tenant, effective, token);
        await transaction.CommitAsync(token);
        return result;
    }

    internal static VerifiedAccess Require(HttpContext http) =>
        http.Features.Get<VerifiedAccess>() ?? throw new AccessProblem(403, "No verified session.");

    internal Task<T> InTenantRecords<T>(HttpContext http, string permission, bool write,
        Func<PocDbContext, CancellationToken, Task<T>> work) =>
        InTenant(http, permission, write, async (scope, _, _, token) =>
        {
            // The access transaction already established the trusted tenant on this connection.
            // Do not rent a second connection while holding the first one.
            var options = new DbContextOptionsBuilder<PocDbContext>().UseNpgsql(db.Database.GetDbConnection()).Options;
            await using var records = new PocDbContext(options, scope.Context);
            await records.Database.UseTransactionAsync(db.Database.CurrentTransaction!.GetDbTransaction(), token);
            return await work(records, token);
        });

    internal void Audit(HttpContext http, string action, string outcome, Guid? target = null,
        Guid? actor = null, Guid? tenant = null, string? newValue = null)
    {
        var access = http.Features.Get<VerifiedAccess>();
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = actor ?? access?.UserId,
            TenantId = tenant ?? access?.Tenant?.Id,
            Action = action,
            TargetId = target,
            Outcome = outcome,
            NewValue = newValue,
            CorrelationId = http.TraceIdentifier[..Math.Min(128, http.TraceIdentifier.Length)],
        });
    }

    internal async Task LogDenial(HttpContext http, Guid? target = null)
    {
        // The failed operation might have rolled back tracked changes. Never flush them
        // as part of the separate denial audit transaction.
        db.ChangeTracker.Clear();
        if (target is null && Guid.TryParse(http.GetRouteValue("id")?.ToString(), out var routeId))
        {
            target = routeId;
        }
        Audit(http, "authorization.deny", "denied", target);
        await db.SaveChangesAsync(http.RequestAborted);
    }

    internal async Task LogCommercialDenial(HttpContext http, string? feature)
    {
        db.ChangeTracker.Clear();
        var scope = http.Features.Get<VerifiedAccess>();
        var tenant = Guid.TryParse(http.GetRouteValue("id")?.ToString(), out var requested)
            ? requested : scope?.Tenant?.Id;
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = scope?.UserId, TenantId = tenant, TargetId = tenant,
            FeatureCode = feature, Action = "commercial.authorization.deny", Outcome = "denied",
            CorrelationId = http.TraceIdentifier[..Math.Min(128, http.TraceIdentifier.Length)],
        });
        await db.SaveChangesAsync(http.RequestAborted);
    }
}
