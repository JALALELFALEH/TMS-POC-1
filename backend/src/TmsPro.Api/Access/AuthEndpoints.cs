using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TmsPro.Infrastructure.Access;

namespace TmsPro.Api.Access;

internal static class AuthEndpoints
{
    internal static void MapAccessEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Authentication");
        auth.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return TypedResults.Ok(new { token = antiforgery.GetAndStoreTokens(http).RequestToken });
        });
        auth.MapPost("/login", Login).RequireRateLimiting("login").Produces(401).Produces(429).ProducesProblem(400);
        auth.MapPost("/logout", Logout).RequireAuthorization().Produces(401).ProducesProblem(400);
        auth.MapGet("/me", Me).RequireAuthorization().Produces(401);
        auth.MapGet("/tenants", Tenants).RequireAuthorization().Produces(401);
        auth.MapPost("/select-tenant", SelectTenant).RequireAuthorization().Produces(401).ProducesProblem(403).ProducesProblem(400);
        app.MapTenantAdministration();
        if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("PocAuth:EnableIsolationEndpoints"))
        {
            app.MapIsolationEndpoints();
        }
    }

    private static async Task<IResult> Login(LoginInput input, HttpContext http, AccessDb db,
        UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, LoginTiming timing,
        AccessRequests access, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (http.User.Identity?.IsAuthenticated == true)
        {
            throw new AccessProblem(409, "Sign out before signing in again.");
        }
        if (string.IsNullOrWhiteSpace(input.Email) || input.Email.Length > 256 ||
            string.IsNullOrEmpty(input.Password) || input.Password.Length > 256)
        {
            throw new AccessProblem(400, "Invalid sign-in input.");
        }

        var user = await users.FindByEmailAsync(input.Email.Trim());
        var authenticated = false;
        if (user is { IsActive: true })
        {
            var result = await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true);
            authenticated = result.Succeeded;
            if (result.IsLockedOut)
            {
                timing.VerifyDummy(input.Password);
            }
        }
        else
        {
            timing.VerifyDummy(input.Password);
        }

        if (!authenticated || user is null)
        {
            access.Audit(http, "login", "failure", actor: user?.Id);
            await db.SaveChangesAsync(token);
            return Results.Problem(statusCode: 401, title: "Invalid email or password.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccessScope.SetActor(db, user.Id, token);
        var memberships = await access.ActiveTenants(user.Id).Take(2).ToListAsync(token);
        var now = DateTimeOffset.UtcNow;
        var session = new AuthenticationSession
        {
            Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = now, ExpiresAt = now.AddHours(8),
            TenantId = memberships.Count == 1 ? memberships[0].Id : null,
        };
        db.Sessions.Add(session);
        access.Audit(http, "login", "success", actor: user.Id, tenant: session.TenantId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
            new Claim(AccessServices.SessionClaim, session.Id.ToString("D")),
            new Claim(AccessServices.StampClaim, await users.GetSecurityStampAsync(user)),
        ], AccessServices.Cookie);
        await http.SignInAsync(AccessServices.Cookie, new ClaimsPrincipal(identity),
            new AuthenticationProperties { ExpiresUtc = session.ExpiresAt, IsPersistent = false, AllowRefresh = false });
        return Results.NoContent();
    }

    private static async Task<IResult> Logout(HttpContext http, AccessDb db, AccessRequests access, CancellationToken token)
    {
        var scope = AccessRequests.Require(http);
        var session = await db.Sessions.SingleAsync(item => item.Id == scope.SessionId && item.UserId == scope.UserId, token);
        session.RevokedAt = DateTimeOffset.UtcNow;
        access.Audit(http, "logout", "success", scope.UserId);
        access.Audit(http, "session.revoke", "success", scope.UserId);
        await db.SaveChangesAsync(token);
        await http.SignOutAsync(AccessServices.Cookie);
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext http, AccessDb db, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        var scope = AccessRequests.Require(http);
        var email = await db.Users.Where(row => row.Id == scope.UserId).Select(row => row.Email).SingleAsync(token);
        return Results.Ok(new
        {
            id = scope.UserId, email, platformRole = scope.PlatformAdministrator ? "PlatformSuperAdmin" : null,
            tenant = scope.Tenant, permissions = scope.Permissions.Order(StringComparer.Ordinal),
        });
    }

    private static async Task<IResult> Tenants(HttpContext http, AccessDb db, AccessRequests access, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        var scope = AccessRequests.Require(http);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccessScope.SetActor(db, scope.UserId, token);
        var choices = await access.ActiveTenants(scope.UserId).ToListAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(choices);
    }

    private static async Task<IResult> SelectTenant(SelectTenantInput input, HttpContext http,
        AccessDb db, AccessRequests access, CancellationToken token)
    {
        var scope = AccessRequests.Require(http);
        if (input.TenantId == Guid.Empty)
        {
            throw new AccessProblem(400, "Tenant is required.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccessScope.LockTenant(db, input.TenantId, token);
        await AccessScope.SetActor(db, scope.UserId, token);
        if (!await access.ActiveMemberships(scope.UserId).AnyAsync(item => item.TenantId == input.TenantId, token))
        {
            throw new AccessProblem(403, "Tenant membership is not active.", input.TenantId);
        }
        var now = DateTimeOffset.UtcNow;
        var session = await db.Sessions.SingleOrDefaultAsync(item => item.Id == scope.SessionId &&
            item.UserId == scope.UserId && item.RevokedAt == null && item.ExpiresAt > now, token);
        if (session is null)
        {
            return Results.Unauthorized();
        }
        session.TenantId = input.TenantId;
        access.Audit(http, "tenant.select", "success", input.TenantId, tenant: input.TenantId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.NoContent();
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record LoginInput(string Email, string Password);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record SelectTenantInput(Guid TenantId);
}
