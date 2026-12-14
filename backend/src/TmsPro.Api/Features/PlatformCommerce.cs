using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Infrastructure.Access;

namespace TmsPro.Api.Features;

internal sealed record Company(Guid Id, string Code, string Name, bool IsActive, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);
internal sealed record CommercialAudit(Guid Id, Guid? ActorId, string? Actor, Guid? TenantId, string? FeatureCode,
    string Action, DateTimeOffset OccurredAt, string Outcome, string CorrelationId, string? PreviousValue, string? NewValue);

internal sealed class PlatformCommerce(AccessDb db)
{
    internal async Task<T> Run<T>(HttpContext http, Guid? lockCompany,
        Func<Guid, CancellationToken, Task<T>> work)
    {
        var scope = AccessRequests.Require(http);
        if (!scope.PlatformAdministrator)
        {
            throw new AccessProblem(403, "Platform administrator required.");
        }
        var token = http.RequestAborted;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccessScope.SetActor(db, scope.UserId, token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_catalog.set_config('app.commercial_admin','on',true)", token);
        if (!await db.Database.SqlQuery<bool>($"""SELECT tmspro.is_platform_actor() AS "Value" """).SingleAsync(token))
        {
            throw new AccessProblem(403, "Platform administrator is not active.");
        }
        if (lockCompany is Guid id)
        {
            await AccessScope.LockTenant(db, id, token);
        }
        var result = await work(scope.UserId, token);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return result;
    }

    internal IQueryable<Company> Companies(Guid? id = null) =>
        db.Database.SqlQuery<Company>($"SELECT * FROM tmspro.platform_companies({id}::uuid)");

    internal async Task<Company> Company(Guid id, CancellationToken token) =>
        await Companies(id).SingleOrDefaultAsync(token) ?? throw new AccessProblem(404, "Company not found.", id);

    internal async Task<CommercialAudit[]> History(Guid? id, CancellationToken token) =>
        await db.Database.SqlQuery<CommercialAudit>($"SELECT * FROM tmspro.platform_commercial_history({id}::uuid)")
            .OrderByDescending(row => row.OccurredAt).ThenByDescending(row => row.Id).ToArrayAsync(token);

    internal void Audit(HttpContext http, Guid actor, Guid? tenant, string action, string? code, object? previous, object? next)
    {
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = actor,
            TenantId = tenant,
            TargetId = tenant,
            FeatureCode = code,
            Action = action,
            Outcome = "success",
            PreviousValue = previous is null ? null : JsonSerializer.Serialize(previous, JsonSerializerOptions.Web),
            NewValue = next is null ? null : JsonSerializer.Serialize(next, JsonSerializerOptions.Web),
            CorrelationId = http.TraceIdentifier[..Math.Min(128, http.TraceIdentifier.Length)],
        });
    }
}
