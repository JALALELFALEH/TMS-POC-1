using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Api.Access;
using TmsPro.Infrastructure;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Api.Features;

internal static class FeatureEndpoints
{
    internal static void MapFeatureEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/v1/admin").WithTags("Platform commercial control plane")
            .RequireAuthorization("PlatformSuperAdmin");
        Document(admin.MapGet("/dashboard", Dashboard));
        Document(admin.MapGet("/tenants", Companies));
        Document(admin.MapPost("/tenants", CreateCompany)).Produces(201);
        Document(admin.MapGet("/tenants/{id:guid}", (Guid id, HttpContext http, PlatformCommerce commerce) =>
            commerce.Run(http, null, async (_, token) => Results.Ok(await commerce.Company(id, token)))));
        Document(admin.MapPatch("/tenants/{id:guid}", (Guid id, CompanyPatch input, HttpContext http, PlatformCommerce commerce, AccessDb db) =>
            UpdateCompany(id, Required(input.Code, 40).ToUpperInvariant(), Required(input.Name, 200), null, http, commerce, db)));
        Document(admin.MapPost("/tenants/{id:guid}/activate", (Guid id, HttpContext http, PlatformCommerce commerce, AccessDb db) =>
            UpdateCompany(id, null, null, true, http, commerce, db)));
        Document(admin.MapPost("/tenants/{id:guid}/deactivate", (Guid id, HttpContext http, PlatformCommerce commerce, AccessDb db) =>
            UpdateCompany(id, null, null, false, http, commerce, db)));
        Document(admin.MapGet("/features", (HttpContext http, PlatformCommerce commerce, FeatureStore features) =>
            commerce.Run(http, null, async (_, token) =>
            {
                var snapshot = await features.Read(null, token);
                return Results.Ok(snapshot.Definitions.OrderBy(row => row.Code).Select(row => Catalog(snapshot, row)));
            })));
        Document(admin.MapGet("/features/{code}", (string code, HttpContext http, PlatformCommerce commerce, FeatureStore features) =>
            commerce.Run(http, null, async (_, token) =>
            {
                var snapshot = await features.Read(null, token);
                return Results.Ok(Catalog(snapshot, Find(snapshot, code)));
            })));
        Document(admin.MapPatch("/features/{code}", ChangeDefinition));
        Document(admin.MapGet("/tenants/{id:guid}/features", CompanyFeatures));
        Document(admin.MapPut("/tenants/{id:guid}/features/{code}", (Guid id, string code, GrantInput input,
            HttpContext http, PlatformCommerce commerce, FeatureStore features, AccessDb db) =>
                ChangeGrant(id, code, input.Version, input.Enabled ?? throw new AccessProblem(400, "Enabled is required."),
                    null, http, commerce, features, db)));
        Document(admin.MapPut("/tenants/{id:guid}/features/{code}/configuration", (Guid id, string code, ConfigurationInput input,
            HttpContext http, PlatformCommerce commerce, FeatureStore features, AccessDb db) =>
                ChangeGrant(id, code, input.Version, null, input, http, commerce, features, db)));
        Document(admin.MapGet("/tenants/{id:guid}/configuration-history", (Guid id, HttpContext http, PlatformCommerce commerce) =>
            commerce.Run(http, null, async (_, token) =>
            {
                await commerce.Company(id, token);
                return Results.Ok(await commerce.History(id, token));
            })));

        Document(app.MapGet("/api/v1/tenant/features", TenantFeatures).RequireAuthorization().WithTags("Tenant features"));
        if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("PocFeatures:EnablePocAction"))
        {
            Document(app.MapPost("/api/v1/tenant/configurable-action", ExecutePoc)
                .RequireAuthorization(FeatureAccess.PocPolicy).WithTags("Local POC only")).Produces(201);
        }
    }

    private static RouteHandlerBuilder Document(RouteHandlerBuilder route) =>
        route.Produces(401).Produces(403).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

    private static Task<IResult> Dashboard(HttpContext http, PlatformCommerce commerce, AccessDb db) =>
        commerce.Run<IResult>(http, null, async (_, token) =>
        {
            var counts = await commerce.Companies().GroupBy(row => row.IsActive)
                .Select(group => new { active = group.Key, count = group.Count() }).ToArrayAsync(token);
            var active = counts.SingleOrDefault(row => row.active)?.count ?? 0;
            var inactive = counts.SingleOrDefault(row => !row.active)?.count ?? 0;
            var features = await db.Features.CountAsync(row => row.IsActive, token);
            return Results.Ok(new { totalCompanies = active + inactive, activeCompanies = active, inactiveCompanies = inactive,
                availableFeatures = features, recent = (await commerce.History(null, token)).Take(10) });
        });

    private static Task<IResult> Companies(string? search, HttpContext http, PlatformCommerce commerce) =>
        commerce.Run<IResult>(http, null, async (_, token) =>
        {
            var query = commerce.Companies();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = Required(search, 200).ToUpperInvariant();
                query = query.Where(row => row.Code.ToUpper().Contains(term) || row.Name.ToUpper().Contains(term));
            }
            return Results.Ok(await query.OrderBy(row => row.Code).Take(200).ToArrayAsync(token));
        });

    private static Task<IResult> CreateCompany(CompanyInput input, HttpContext http, PlatformCommerce commerce,
        AccessDb db, ILookupNormalizer normalizer) =>
        commerce.Run<IResult>(http, null, async (actor, token) =>
        {
            var id = Guid.NewGuid();
            var code = Required(input.Code, 40).ToUpperInvariant();
            var name = Required(input.Name, 200);
            var admin = normalizer.NormalizeEmail(Required(input.InitialAdminEmail, 256));
            await ExecuteCompanyChange(() => db.Database.SqlQuery<bool>(
                $"""SELECT tmspro.platform_company_create({id},{code},{name},{admin}) AS "Value" """).SingleAsync(token));
            var company = await commerce.Company(id, token);
            commerce.Audit(http, actor, id, "commercial.company.create", null, null, company);
            return Results.Created($"/api/v1/admin/tenants/{id}", company);
        });

    private static Task<IResult> UpdateCompany(Guid id, string? code, string? name, bool? active,
        HttpContext http, PlatformCommerce commerce, AccessDb db) =>
        commerce.Run<IResult>(http, id, async (actor, token) =>
        {
            var previous = await commerce.Company(id, token);
            await ExecuteCompanyChange(() => db.Database.SqlQuery<bool>(
                $"""SELECT tmspro.platform_company_update({id},{code}::text,{name}::text,{active}::boolean) AS "Value" """).SingleAsync(token));
            var next = await commerce.Company(id, token);
            var action = active is null ? "update" : active.Value ? "activate" : "deactivate";
            commerce.Audit(http, actor, id, $"commercial.company.{action}", null, previous, next);
            return Results.Ok(next);
        });

    private static async Task ExecuteCompanyChange(Func<Task<bool>> command)
    {
        try
        {
            if (!await command())
            {
                throw new AccessProblem(400, "Select an existing active non-platform account for the initial administrator.");
            }
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new AccessProblem(409, "Company code already exists.");
        }
    }

    private static Task<IResult> ChangeDefinition(string code, DefinitionInput input, HttpContext http,
        PlatformCommerce commerce, FeatureStore features, AccessDb db) =>
        commerce.Run<IResult>(http, null, async (actor, token) =>
        {
            var active = input.IsActive ?? throw new AccessProblem(400, "IsActive is required.");
            await features.LockCatalog(true, token);
            var old = Find(await features.Read(null, token), code);
            await db.Database.SqlQuery<bool>($"""SELECT tmspro.platform_feature_update({code},{active}) AS "Value" """).SingleAsync(token);
            commerce.Audit(http, actor, null, "commercial.feature.availability", code,
                new { isActive = old.IsActive }, new { isActive = active });
            return Results.NoContent();
        });

    private static Task<IResult> CompanyFeatures(Guid id, HttpContext http, PlatformCommerce commerce, FeatureStore features) =>
        commerce.Run<IResult>(http, null, async (_, token) =>
        {
            var company = await commerce.Company(id, token);
            var snapshot = await features.Read(id, token);
            return Results.Ok(snapshot.Definitions.OrderBy(row => row.Code).Select(row =>
            {
                var grant = snapshot.Grant(row.Id);
                var state = snapshot.Evaluate(row.Id);
                return new
                {
                    definition = Catalog(snapshot, row), configured = grant?.IsEnabled ?? false,
                    effective = company.IsActive && state.Available, state.BlockedBy, tenantActive = company.IsActive,
                    configuration = Configuration(grant), version = grant?.Version ?? 0,
                    updatedAtUtc = grant?.UpdatedAtUtc, updatedByUserId = grant?.UpdatedByUserId,
                };
            }));
        });

    private static Task<IResult> ChangeGrant(Guid id, string code, long? version, bool? enabled, ConfigurationInput? configuration,
        HttpContext http, PlatformCommerce commerce, FeatureStore features, AccessDb db) =>
        commerce.Run<IResult>(http, id, async (actor, token) =>
        {
            if (version is not >= 0)
            {
                throw new AccessProblem(400, "A nonnegative version is required.");
            }
            await commerce.Company(id, token);
            var feature = Find(await features.Read(null, token), code);
            var grant = await db.TenantFeatures.SingleOrDefaultAsync(row => row.TenantId == id && row.FeatureId == feature.Id, token);
            if ((grant?.Version ?? 0) != version)
            {
                throw new AccessProblem(409, "Commercial configuration changed. Reload before saving.");
            }
            var previous = GrantValue(grant);
            if (grant is null && (configuration is null || feature.Code == InvoiceApproval.Feature))
            {
                grant = new TenantFeature
                {
                    TenantId = id, FeatureId = feature.Id, CreatedAtUtc = DateTimeOffset.UtcNow,
                    ConfigurationSchemaVersion = feature.ConfigurationSchemaVersion,
                    ConfigurationLimit = feature.Code == FeatureAvailability.PocFeature ? FeatureAvailability.DefaultLimit : null,
                };
                db.TenantFeatures.Add(grant);
            }
            if (configuration is not null)
            {
                if (configuration.SchemaVersion != FeatureAvailability.SchemaVersion)
                    throw new AccessProblem(400, "Configuration schema version 1 is required.");
                if (feature.Code == InvoiceApproval.Feature && configuration.Limit is null)
                {
                    var amount = configuration.ApprovalThresholdMad;
                    if (amount is null || !System.Text.RegularExpressions.Regex.IsMatch(amount, @"\A[0-9]{1,17}(\.[0-9]{1,2})?\z") ||
                        !decimal.TryParse(amount, System.Globalization.NumberStyles.AllowDecimalPoint,
                            System.Globalization.CultureInfo.InvariantCulture, out var threshold) ||
                        threshold is <= 0 or > InvoiceApproval.MaximumThreshold)
                        throw new AccessProblem(400, "Approval threshold must be a positive MAD decimal string with up to two decimal places.");
                    grant!.ApprovalThresholdMad = threshold;
                }
                else if (feature.Code == FeatureAvailability.PocFeature && configuration.ApprovalThresholdMad is null &&
                    configuration.Limit is >= 1 and <= FeatureAvailability.MaximumLimit)
                {
                    if (grant is null) throw new AccessProblem(409, "Create the entitlement before changing its configuration.");
                    grant.ConfigurationLimit = configuration.Limit;
                }
                else throw new AccessProblem(400, "Configuration does not match the feature schema.");
            }
            else
            {
                if (feature.Code == InvoiceApproval.Feature && enabled == true && grant!.ApprovalThresholdMad is null)
                    throw new AccessProblem(409, "Configure the approval threshold before enabling the feature.");
                grant!.IsEnabled = enabled!.Value;
                grant.GrantedByUserId = actor;
            }
            // Configuring a new approval feature creates a disabled grant with an audit actor.
            if (grant!.GrantedByUserId == Guid.Empty) grant.GrantedByUserId = actor;
            grant.Version++;
            grant.UpdatedByUserId = actor;
            grant.UpdatedAtUtc = DateTimeOffset.UtcNow;
            var action = configuration is not null ? "configuration" : enabled == true ? "grant" : "revoke";
            commerce.Audit(http, actor, id, $"commercial.feature.{action}", code, previous, GrantValue(grant));
            return Results.Ok(GrantValue(grant));
        });

    private static Task<IResult> TenantFeatures(HttpContext http, AccessRequests access, FeatureStore features) =>
        access.InTenant<IResult>(http, null, false, async (_, tenant, effective, token) =>
        {
            var snapshot = await features.Read(tenant, token);
            return Results.Ok(snapshot.Definitions.OrderBy(row => row.Code).Select(row =>
            {
                var available = snapshot.Evaluate(row.Id).Available;
                return new
                {
                    row.Code, row.Name, effective = available, row.IsImplemented,
                    canExecute = row.Code == FeatureAvailability.PocFeature &&
                        effective.Contains(FeatureAvailability.PocPermission) &&
                        snapshot.Allows(FeatureAvailability.PocPermission, row.Code),
                    configuration = available ? Configuration(snapshot.Grant(row.Id)) : null,
                };
            }));
        });

    private static async Task<IResult> ExecutePoc(ActionInput input, HttpContext http, NpgsqlDataSource source, CancellationToken token)
    {
        var scope = AccessRequests.Require(http);
        var limit = http.Features.Get<ConfiguredAction>()?.Limit ?? throw new AccessProblem(403, "Feature not available.");
        if (input.Quantity is not >= 1 || input.Quantity > limit)
        {
            throw new AccessProblem(400, $"Quantity must be from 1 through {limit}.");
        }
        var id = Guid.NewGuid();
        await new TenantOperation(source, scope.Context).ExecuteAsync(async (db, ct) =>
        {
            db.Records.Add(new TenantIsolationRecord(id, $"poc-action-{id:N}", $"Quantity: {input.Quantity}"));
            await db.SaveChangesAsync(ct);
            return true;
        }, token);
        return Results.Created($"/api/v1/isolation-records/{id}", new { id, input.Quantity, limit });
    }

    private static object Catalog(FeatureAvailability snapshot, FeatureDefinition row) => new
    {
        row.Id, row.Code, row.Name, row.Description, row.IsActive, row.IsImplemented, row.ConfigurationSchemaVersion,
        row.CreatedAtUtc, row.UpdatedAtUtc,
        dependencies = snapshot.Dependencies.Where(link => link.FeatureId == row.Id)
            .Select(link => snapshot.Definitions.Single(item => item.Id == link.RequiredFeatureId).Code),
        permissions = snapshot.Mappings.Where(link => link.FeatureId == row.Id).Select(link => link.PermissionCode),
    };

    private static FeatureDefinition Find(FeatureAvailability snapshot, string code) =>
        snapshot.Definitions.SingleOrDefault(row => row.Code == code) ?? throw new AccessProblem(404, "Feature not found.");

    private static object? Configuration(TenantFeature? grant) => grant switch
    {
        { ApprovalThresholdMad: decimal threshold } => new
        {
            schemaVersion = grant.ConfigurationSchemaVersion,
            approvalThresholdMad = InvoiceCalculator.Format(threshold, 2),
        },
        { ConfigurationLimit: int limit } => new { schemaVersion = grant.ConfigurationSchemaVersion, limit },
        _ => null,
    };

    private static object? GrantValue(TenantFeature? grant) => grant is null ? null : new
    {
        grant.IsEnabled, configuration = Configuration(grant), grant.GrantedByUserId, grant.UpdatedByUserId,
        grant.UpdatedAtUtc, grant.Version,
    };

    private static string Required(string? value, int max)
    {
        var text = value?.Trim();
        return !string.IsNullOrEmpty(text) && text.Length <= max
            ? text : throw new AccessProblem(400, "A required field is missing or too long.");
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CompanyInput(string Code, string Name, string InitialAdminEmail);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CompanyPatch(string Code, string Name);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record DefinitionInput(bool? IsActive);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record GrantInput(bool? Enabled, long? Version);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record ConfigurationInput(int? SchemaVersion, int? Limit, long? Version, string? ApprovalThresholdMad);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record ActionInput(int? Quantity);
}
