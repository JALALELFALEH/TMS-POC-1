using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Api.Features;
using TmsPro.Infrastructure;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Tenancy;
using static TmsPro.Infrastructure.Access.AccessPermissions;

namespace TmsPro.Api.Access;

internal static class TenantAdminEndpoints
{
    internal static void MapTenantAdministration(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Tenant administration");
        Secure(api.MapGet("/tenant/profile", (HttpContext http) => Results.Ok(AccessRequests.Require(http).Tenant)), Profile);
        Secure(api.MapGet("/users", ListUsers), UsersRead);
        Secure(api.MapPost("/users", CreateUser), UsersCreate).Produces(201);
        Secure(api.MapPatch("/users/{id:guid}", UpdateUser), UsersUpdate);
        Secure(api.MapPost("/users/{id:guid}/disable", DisableMembership), UsersDisable);
        Secure(api.MapGet("/permissions", GetPermissions), RolesRead);
        Secure(api.MapGet("/roles", ListRoles), RolesRead);
        Secure(api.MapPost("/roles", CreateRole), RolesCreate).Produces(201);
        Secure(api.MapPut("/roles/{id:guid}/permissions", ReplacePermissions), RolesUpdate);
        Secure(api.MapPut("/users/{id:guid}/roles", ReplaceRoles), RolesAssign);
    }

    internal static void MapIsolationEndpoints(this WebApplication app)
    {
        var records = app.MapGroup("/api/v1/isolation-records").WithTags("Local POC only");
        Secure(records.MapGet("", (HttpContext http, AccessRequests access, NpgsqlDataSource source) =>
            access.InTenant(http, RecordsRead, false, async (scope, _, _, token) =>
                Results.Ok(await new TenantOperation(source, scope.Context).ExecuteAsync(
                    (db, ct) => db.Records.AsNoTracking().OrderBy(row => row.Reference).Take(100).ToArrayAsync(ct), token)))), RecordsRead);
        Secure(records.MapGet("/{id:guid}", (Guid id, HttpContext http, AccessRequests access, NpgsqlDataSource source) =>
            access.InTenant(http, RecordsRead, false, async (scope, _, _, token) =>
            {
                var row = await new TenantOperation(source, scope.Context).ExecuteAsync(
                    (db, ct) => db.Records.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct), token);
                return row is null ? Results.NotFound() : Results.Ok(row);
            })), RecordsRead);
        Secure(records.MapPost("", (CreateRecord input, HttpContext http, AccessRequests access, NpgsqlDataSource source) =>
            access.InTenant(http, RecordsCreate, true, async (scope, _, _, token) =>
            {
                var reference = Required(input.Reference, 100);
                var row = new TenantIsolationRecord(Guid.NewGuid(), reference, input.Description ?? "");
                if (row.Description.Length > 2000)
                {
                    throw new AccessProblem(400, "Description is too long.");
                }
                await new TenantOperation(source, scope.Context).ExecuteAsync(async (db, ct) =>
                {
                    db.Records.Add(row);
                    await db.SaveChangesAsync(ct);
                    return true;
                }, token);
                return Results.Created($"/api/v1/isolation-records/{row.Id}", row);
            })), RecordsCreate).Produces(201);
    }

    private static RouteHandlerBuilder Secure(RouteHandlerBuilder route, string permission) =>
        route.RequireAuthorization(permission).Produces(401).Produces(403)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

    private static Task<IResult> ListUsers(HttpContext http, AccessDb db, AccessRequests access) =>
        access.InTenant(http, UsersRead, false, async (_, tenant, _, token) =>
        {
            var memberships = await (from membership in db.Memberships.AsNoTracking()
                                     join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
                                     where membership.TenantId == tenant
                                     orderby membership.DisplayName, user.Id
                                     select new { id = user.Id, user.Email, membership.DisplayName,
                                         membership.IsActive, accountActive = user.IsActive }).Take(100).ToListAsync(token);
            var userIds = memberships.Select(item => item.id).ToArray();
            var assignments = await db.UserRoles.Where(row => row.TenantId == tenant && userIds.Contains(row.UserId))
                .Select(row => new { row.UserId, row.RoleId }).ToListAsync(token);
            var roleIds = assignments.ToLookup(row => row.UserId, row => row.RoleId);
            return Results.Ok(memberships.Select(item => new
            {
                item.id, item.Email, item.DisplayName, item.IsActive, item.accountActive, roleIds = roleIds[item.id],
            }));
        });

    private static Task<IResult> CreateUser(CreateUserInput input, HttpContext http, AccessDb db,
        UserManager<ApplicationUser> users, AccessRequests access) =>
        access.InTenant(http, UsersCreate, true, async (_, tenant, _, token) =>
        {
            var email = Required(input.Email, 256);
            var displayName = Required(input.DisplayName, 120);
            if (input.Password is not { Length: >= 12 and <= 256 })
            {
                throw new AccessProblem(400, "Password does not meet the account requirements.");
            }
            var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email };
            var result = await users.CreateAsync(user, input.Password);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                {
                    throw new AccessProblem(409, "The account cannot be created with that email.");
                }
                throw new AccessProblem(400, "The email or password does not meet the account requirements.");
            }
            db.Memberships.Add(new TenantMembership { TenantId = tenant, UserId = user.Id, DisplayName = displayName });
            access.Audit(http, "user.create", "success", user.Id);
            access.Audit(http, "membership.create", "success", user.Id);
            await db.SaveChangesAsync(token);
            return Results.Created($"/api/v1/users/{user.Id}", new { user.Id });
        });

    private static Task<IResult> UpdateUser(Guid id, UpdateUserInput input, HttpContext http, AccessDb db, AccessRequests access) =>
        access.InTenant(http, UsersUpdate, true, async (_, tenant, _, token) =>
        {
            var membership = await FindMembership(db, tenant, id, token);
            membership.DisplayName = Required(input.DisplayName, 120);
            access.Audit(http, "membership.update", "success", id);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

    private static Task<IResult> DisableMembership(Guid id, HttpContext http, AccessDb db, AccessRequests access) =>
        access.InTenant(http, UsersDisable, true, async (_, tenant, _, token) =>
        {
            var membership = await FindMembership(db, tenant, id, token);
            if (!membership.IsActive)
            {
                return Results.NoContent();
            }
            await ProtectLastAdministrator(db, tenant, id, token);
            membership.IsActive = false;
            access.Audit(http, "membership.disable", "success", id);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

    private static Task<IResult> GetPermissions(HttpContext http, AccessRequests access, FeatureStore features) =>
        access.InTenant(http, RolesRead, false, async (_, tenant, effective, token) =>
        {
            var availability = await features.Read(tenant, token);
            return Results.Ok(effective.Where(availability.IsDelegable).Order(StringComparer.Ordinal));
        });

    private static Task<IResult> ListRoles(HttpContext http, AccessDb db, AccessRequests access, FeatureStore features) =>
        access.InTenant(http, RolesRead, false, async (_, tenant, effective, token) =>
        {
            var roles = await db.Roles.Where(role => role.TenantId == tenant).OrderBy(role => role.Name).Take(100).ToListAsync(token);
            var roleIds = roles.Select(role => role.Id).ToArray();
            var grants = await db.RolePermissions.Where(link => link.TenantId == tenant && roleIds.Contains(link.RoleId))
                .ToListAsync(token);
            var availability = await features.Read(tenant, token);
            var held = grants.Where(link => effective.Contains(link.PermissionCode))
                .ToLookup(link => link.RoleId, link => link.PermissionCode);
            return Results.Ok(roles.Select(role => new
            {
                role.Id, role.Name, role.IsAdministrator,
                permissions = held[role.Id].Where(availability.IsDelegable),
                unavailablePermissions = held[role.Id].Where(code => !availability.IsDelegable(code)),
            }));
        });

    private static Task<IResult> CreateRole(CreateRoleInput input, HttpContext http, AccessDb db, AccessRequests access) =>
        access.InTenant(http, RolesCreate, true, async (_, tenant, _, token) =>
        {
            var name = Required(input.Name, 100);
            if (name.Equals("PlatformSuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("TenantAdministrator", StringComparison.OrdinalIgnoreCase))
            {
                throw new AccessProblem(403, "That role name is reserved.");
            }
            var role = new TenantRole { TenantId = tenant, Id = Guid.NewGuid(), Name = name, NormalizedName = name.ToUpperInvariant() };
            db.Roles.Add(role);
            access.Audit(http, "role.create", "success", role.Id);
            await db.SaveChangesAsync(token);
            return Results.Created($"/api/v1/roles/{role.Id}", new { role.Id, role.Name });
        });

    private static Task<IResult> ReplacePermissions(Guid id, ReplacePermissionsInput input,
        HttpContext http, AccessDb db, AccessRequests access, FeatureStore features) =>
        access.InTenant(http, RolesUpdate, true, async (scope, tenant, effective, token) =>
        {
            var role = await db.Roles.SingleOrDefaultAsync(row => row.TenantId == tenant && row.Id == id, token)
                ?? throw new AccessProblem(404, "Role not found.");
            var existing = await db.RolePermissions.Where(row => row.TenantId == tenant && row.RoleId == id).ToListAsync(token);
            if (role.IsAdministrator || await db.UserRoles.AnyAsync(row =>
                row.TenantId == tenant && row.UserId == scope.UserId && row.RoleId == id, token))
            {
                throw new AccessProblem(403, "This role cannot be edited by the current user.");
            }
            if (input.Permissions is null || input.Permissions.Length > All.Length + 1 || input.Permissions.Any(string.IsNullOrWhiteSpace))
            {
                throw new AccessProblem(400, "Invalid permission list.");
            }
            var desired = input.Permissions.ToHashSet(StringComparer.Ordinal);
            if (!effective.IsSupersetOf(desired) || !effective.IsSupersetOf(existing.Select(row => row.PermissionCode)))
            {
                throw new AccessProblem(403, "Permission is outside your delegation authority.");
            }
            var present = existing.Select(row => row.PermissionCode).ToHashSet(StringComparer.Ordinal);
            var availability = await features.Read(tenant, token);
            EnsureCommercialDelegation(desired.Except(present), availability);
            db.RolePermissions.RemoveRange(existing.Where(row => !desired.Contains(row.PermissionCode)));
            db.RolePermissions.AddRange(desired.Except(present).Select(code => new TenantRolePermission
            {
                TenantId = tenant, RoleId = id, PermissionCode = code,
            }));
            access.Audit(http, "role.permissions.replace", "success", id);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

    private static Task<IResult> ReplaceRoles(Guid id, ReplaceRolesInput input,
        HttpContext http, AccessDb db, AccessRequests access, FeatureStore features) =>
        access.InTenant(http, RolesAssign, true, async (scope, tenant, effective, token) =>
        {
            var membership = await FindMembership(db, tenant, id, token);
            if (id == scope.UserId)
            {
                throw new AccessProblem(403, "You cannot modify your own roles.");
            }
            if (!membership.IsActive)
            {
                throw new AccessProblem(409, "Membership is inactive.");
            }
            if (input.RoleIds is null || input.RoleIds.Length > 100 || input.RoleIds.Contains(Guid.Empty))
            {
                throw new AccessProblem(400, "Invalid role list.");
            }
            var desired = input.RoleIds.ToHashSet();
            var existing = await db.UserRoles.Where(row => row.TenantId == tenant && row.UserId == id).ToListAsync(token);
            var roles = await db.Roles.Where(row => row.TenantId == tenant && desired.Contains(row.Id)).ToListAsync(token);
            if (roles.Count != desired.Count)
            {
                throw new AccessProblem(404, "Role not found.");
            }
            var affected = desired.Concat(existing.Select(row => row.RoleId)).ToArray();
            var grants = await db.RolePermissions.Where(row => row.TenantId == tenant && affected.Contains(row.RoleId))
                .Select(row => row.PermissionCode).Distinct().ToListAsync(token);
            if (!effective.IsSupersetOf(grants))
            {
                throw new AccessProblem(403, "Role grants are outside your delegation authority.");
            }
            var present = existing.Select(row => row.RoleId).ToHashSet();
            var addedRoles = desired.Except(present).ToArray();
            if (addedRoles.Length > 0)
            {
                var addedGrants = await db.RolePermissions
                    .Where(row => row.TenantId == tenant && addedRoles.Contains(row.RoleId))
                    .Select(row => row.PermissionCode).Distinct().ToArrayAsync(token);
                EnsureCommercialDelegation(addedGrants, await features.Read(tenant, token));
            }
            if (!roles.Any(role => role.IsAdministrator))
            {
                await ProtectLastAdministrator(db, tenant, id, token);
            }
            db.UserRoles.RemoveRange(existing.Where(row => !desired.Contains(row.RoleId)));
            db.UserRoles.AddRange(desired.Except(present).Select(role => new TenantUserRole
            {
                TenantId = tenant, UserId = id, RoleId = role,
            }));
            access.Audit(http, "user.roles.replace", "success", id);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

    private static async Task<TenantMembership> FindMembership(AccessDb db, Guid tenant, Guid id, CancellationToken token) =>
        await db.Memberships.SingleOrDefaultAsync(row => row.TenantId == tenant && row.UserId == id, token)
            ?? throw new AccessProblem(404, "User not found.");

    private static async Task ProtectLastAdministrator(AccessDb db, Guid tenant, Guid target, CancellationToken token)
    {
        var activeAdmins = from role in db.Roles
                           join assignment in db.UserRoles
                               on new { role.TenantId, RoleId = role.Id } equals new { assignment.TenantId, assignment.RoleId }
                           join membership in db.Memberships
                               on new { assignment.TenantId, assignment.UserId } equals new { membership.TenantId, membership.UserId }
                           join user in db.Users on membership.UserId equals user.Id
                           where role.TenantId == tenant && role.IsAdministrator && membership.IsActive && user.IsActive
                           select user.Id;
        if (await activeAdmins.AnyAsync(id => id == target, token) && !await activeAdmins.AnyAsync(id => id != target, token))
        {
            throw new AccessProblem(409, "The last active tenant administrator cannot be removed.");
        }
    }

    private static string Required(string? text, int max)
    {
        text = text?.Trim();
        return !string.IsNullOrEmpty(text) && text.Length <= max
            ? text : throw new AccessProblem(400, "A required field is missing or too long.");
    }

    private static void EnsureCommercialDelegation(IEnumerable<string> permissions, FeatureAvailability availability)
    {
        if (permissions.Any(code => !availability.IsDelegable(code)))
        {
            throw new AccessProblem(403, "A commercial feature required by this assignment is unavailable.");
        }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateUserInput(string Email, string DisplayName, string Password);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record UpdateUserInput(string DisplayName);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateRoleInput(string Name);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record ReplacePermissionsInput(string[] Permissions);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record ReplaceRolesInput(Guid[] RoleIds);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateRecord(string Reference, string? Description);
}
