using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.FeatureManagement;

namespace TmsPro.Api.Features;

internal sealed class FeatureStore(AccessDb db)
{
    internal Task LockCatalog(bool exclusive, CancellationToken token) =>
        db.Database.ExecuteSqlRawAsync(exclusive ? "SELECT pg_advisory_xact_lock(310302)" :
            "SELECT pg_advisory_xact_lock_shared(310302)", token);

    internal async Task<FeatureAvailability> Read(Guid? tenant, CancellationToken token)
    {
        var definitions = await db.Features.AsNoTracking().ToArrayAsync(token);
        var dependencies = await db.FeatureDependencies.AsNoTracking().ToArrayAsync(token);
        var mappings = await db.FeaturePermissions.AsNoTracking().ToArrayAsync(token);
        var grants = tenant is Guid id
            ? await db.TenantFeatures.AsNoTracking().Where(row => row.TenantId == id).ToArrayAsync(token)
            : [];
        return new FeatureAvailability(definitions, dependencies, mappings, grants);
    }
}

internal sealed record CommercialRequirement(string Permission, string Feature) : IAuthorizationRequirement;
internal sealed record ConfiguredAction(int Limit);

internal sealed class CommercialHandler(AccessRequests access, FeatureStore features)
    : AuthorizationHandler<CommercialRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CommercialRequirement requirement)
    {
        if (context.Resource is not HttpContext http ||
            http.Features.Get<VerifiedAccess>() is not { Tenant: not null } scope ||
            !scope.Permissions.Contains(requirement.Permission))
        {
            return;
        }

        try
        {
            var decision = await access.InTenant(http, requirement.Permission, false, async (_, tenant, _, token) =>
            {
                var snapshot = await features.Read(tenant, token);
                if (!snapshot.Allows(requirement.Permission, requirement.Feature))
                {
                    return null;
                }
                var definition = snapshot.Definitions.Single(item => item.Code == requirement.Feature);
                return snapshot.Grant(definition.Id)?.ConfigurationLimit is int limit ? new ConfiguredAction(limit) : null;
            });
            if (decision is not null)
            {
                http.Features.Set(decision);
                context.Succeed(requirement);
            }
        }
        catch (AccessProblem problem) when (problem.Status == 403)
        {
            context.Fail();
        }
    }
}

internal static class FeatureAccess
{
    internal const string PocPolicy = "CommercialPocAction";

    internal static void AddFeatures(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<FeatureStore>();
        builder.Services.AddScoped<PlatformCommerce>();
        builder.Services.AddScoped<IAuthorizationHandler, CommercialHandler>();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(PocPolicy, policy => policy.RequireAuthenticatedUser().AddRequirements(
                new CommercialRequirement(FeatureAvailability.PocPermission, FeatureAvailability.PocFeature)));
    }
}
