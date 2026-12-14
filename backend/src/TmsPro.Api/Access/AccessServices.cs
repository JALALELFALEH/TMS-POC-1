using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Api.Features;
using TmsPro.Infrastructure.Access;

namespace TmsPro.Api.Access;

internal static class AccessServices
{
    internal static readonly string Cookie = IdentityConstants.ApplicationScheme;
    internal const string SessionClaim = "tms_session";
    internal const string StampClaim = "tms_stamp";

    internal static void AddAccess(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        var developmentHttp = builder.Environment.IsDevelopment() &&
                              builder.Configuration.GetValue<bool>("PocAuth:AllowDevelopmentHttp");
        var cookieSecurity = developmentHttp ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        var keyPath = builder.Configuration["PocAuth:KeyDirectory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TmsPro.Poc", "keys");
        services.AddDataProtection().SetApplicationName("TmsPro.Poc01")
            .PersistKeysToFileSystem(new DirectoryInfo(keyPath));

        services.AddDbContext<AccessDb>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddIdentityCore<ApplicationUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Password.RequiredLength = 12;
        }).AddEntityFrameworkStores<AccessDb>().AddSignInManager();
        services.AddSingleton<LoginTiming>();
        services.AddScoped<AccessRequests>();
        services.AddScoped<ApiCookieEvents>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AccessAuthorizationResult>();
        services.AddAuthentication(Cookie).AddCookie(Cookie, options =>
        {
            options.Cookie.Name = "tms-poc-auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = cookieSecurity;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.EventsType = typeof(ApiCookieEvents);
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "tms-poc-csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = cookieSecurity;
        });
        services.AddAuthorization(options =>
        {
            foreach (var permission in AccessPermissions.All)
            {
                options.AddPolicy(permission, policy => policy.RequireAuthenticatedUser()
                    .RequireAssertion(context => context.Resource is HttpContext http &&
                        http.Features.Get<VerifiedAccess>()?.Permissions.Contains(permission) == true));
            }

            options.AddPolicy("PlatformSuperAdmin", policy => policy.RequireAuthenticatedUser()
                .RequireAssertion(context => context.Resource is HttpContext http &&
                    http.Features.Get<VerifiedAccess>()?.PlatformAdministrator == true));
        });

        var attemptLimit = builder.Environment.IsDevelopment()
            ? Math.Clamp(builder.Configuration.GetValue("PocAuth:LoginAttemptsPerMinute", 20), 5, 200)
            : 20;
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (rejection, token) =>
            {
                var http = rejection.HttpContext;
                http.RequestServices.GetRequiredService<AccessRequests>().Audit(http, "login.rate_limit", "denied");
                await http.RequestServices.GetRequiredService<AccessDb>().SaveChangesAsync(token);
            };
            options.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                {
                    Window = TimeSpan.FromMinutes(1),
                    PermitLimit = attemptLimit,
                    QueueLimit = 0,
                }));
        });
    }

    internal static void UseAccess(this WebApplication app)
    {
        app.UseAuthentication();
        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/api/v1"))
            {
                http.Response.Headers.CacheControl = "no-store";
                if (http.User.Identity?.IsAuthenticated == true)
                {
                    var access = await http.RequestServices.GetRequiredService<AccessRequests>().Resolve(http);
                    if (access is not null)
                    {
                        http.Features.Set(access);
                    }
                }
            }
            await next(http);
        });
        app.UseAuthorization();
        app.UseRateLimiter();
        app.Use(async (http, next) =>
        {
            if (http.GetEndpoint() is not null && http.Request.Path.StartsWithSegments("/api/v1") &&
                !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) &&
                !HttpMethods.IsOptions(http.Request.Method))
            {
                try
                {
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                }
                catch (AntiforgeryValidationException)
                {
                    await Results.Problem(statusCode: 400, title: "Invalid antiforgery token.").ExecuteAsync(http);
                    return;
                }
            }

            try
            {
                await next(http);
            }
            catch (AccessProblem problem) when (!http.Response.HasStarted)
            {
                if (problem.Status == 403)
                {
                    await http.RequestServices.GetRequiredService<AccessRequests>().LogDenial(http, problem.Target);
                }
                await Results.Problem(statusCode: problem.Status, title: problem.Message).ExecuteAsync(http);
            }
            catch (DbUpdateException exception) when (!http.Response.HasStarted &&
                (exception is DbUpdateConcurrencyException ||
                 exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }))
            {
                await Results.Problem(statusCode: 409, title: "The operation conflicts with an existing item.").ExecuteAsync(http);
            }
        });
    }
}

internal sealed class ApiCookieEvents(AccessDb db) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (!Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            !Guid.TryParse(principal.FindFirstValue(AccessServices.SessionClaim), out var sessionId))
        {
            context.RejectPrincipal();
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var stamp = principal.FindFirstValue(AccessServices.StampClaim);
        var session = await (from item in db.Sessions.AsNoTracking()
                             join user in db.Users.AsNoTracking() on item.UserId equals user.Id
                             where item.Id == sessionId && user.Id == actor && user.IsActive &&
                                 item.RevokedAt == null && item.ExpiresAt > now && user.SecurityStamp == stamp
                             select item).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
        if (stamp is null || session is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(AccessServices.Cookie);
            return;
        }

        context.HttpContext.Features.Set(session);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    }
}

internal sealed class LoginTiming
{
    private readonly PasswordHasher<ApplicationUser> hasher = new();
    private readonly ApplicationUser dummy = new();
    private readonly string dummyHash;

    public LoginTiming() => dummyHash = hasher.HashPassword(dummy, Guid.NewGuid().ToString("N"));

    internal void VerifyDummy(string password) => hasher.VerifyHashedPassword(dummy, dummyHash, password);
}

internal sealed class AccessAuthorizationResult : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler fallback = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (result.Forbidden)
        {
            var access = context.RequestServices.GetRequiredService<AccessRequests>();
            var commercial = policy.Requirements.OfType<CommercialRequirement>().FirstOrDefault();
            if (commercial is not null || context.Request.Path.StartsWithSegments("/api/v1/admin"))
            {
                await access.LogCommercialDenial(context, commercial?.Feature);
            }
            else
            {
                await access.LogDenial(context);
            }
        }
        await fallback.HandleAsync(next, context, policy, result);
    }
}
