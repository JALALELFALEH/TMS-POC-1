using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TmsPro.Infrastructure.Access;

internal static class SeedAccounts
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");

    internal static async Task Run(string connection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AccessDb>(options => options.UseNpgsql(connection));
        services.AddIdentityCore<ApplicationUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
        }).AddEntityFrameworkStores<AccessDb>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccessDb>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var accounts = new[]
        {
            new Seed(1, "platform", "Platform administrator", "PLATFORM", null, null, []),
            new Seed(2, "admin-a", "Administrator A", "ADMIN_A", A, "TenantAdministrator", AccessPermissions.All),
            new Seed(3, "accountant-a", "Accountant A", "ACCOUNTANT_A", A, "Accountant",
                [AccessPermissions.Profile, AccessPermissions.RecordsRead, AccessPermissions.RecordsCreate]),
            new Seed(4, "admin-b", "Administrator B", "ADMIN_B", B, "TenantAdministrator", AccessPermissions.All),
            new Seed(5, "employee-b", "Employee B", "EMPLOYEE_B", B, "Employee", [AccessPermissions.Profile]),
        };

        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var seed in accounts)
        {
            var id = Guid.Parse($"20000000-0000-4000-8000-{seed.Index:D12}");
            var email = $"{seed.Alias}@example.test";
            var existing = await users.FindByEmailAsync(email);
            if (existing is not null)
            {
                if (existing.Id != id)
                {
                    throw new InvalidOperationException("A reserved seed address belongs to a different account.");
                }
                continue;
            }
            var password = Environment.GetEnvironmentVariable($"POC_SEED_{seed.SecretKey}_PASSWORD")
                ?? throw new InvalidOperationException($"Supply POC_SEED_{seed.SecretKey}_PASSWORD.");
            var user = new ApplicationUser { Id = id, UserName = email, Email = email };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Seed account could not be created: {seed.Alias}.");
            }
            if (seed.Tenant is not Guid tenant)
            {
                db.PlatformAdministrators.Add(new PlatformAdministrator { UserId = id });
            }
            else
            {
                await AccessScope.LockTenant(db, tenant, CancellationToken.None);
                await AccessScope.SetTenant(db, tenant, CancellationToken.None);
                var normalized = seed.Role!.ToUpperInvariant();
                var role = await db.Roles.SingleOrDefaultAsync(row => row.TenantId == tenant && row.NormalizedName == normalized);
                if (role is null)
                {
                    role = new TenantRole
                    {
                        TenantId = tenant, Id = Guid.Parse($"30000000-0000-4000-8000-{seed.Index:D12}"),
                        Name = seed.Role, NormalizedName = normalized, IsAdministrator = seed.Role == "TenantAdministrator",
                    };
                    db.Roles.Add(role);
                    db.RolePermissions.AddRange(seed.Permissions.Select(code => new TenantRolePermission
                    {
                        TenantId = tenant, RoleId = role.Id, PermissionCode = code,
                    }));
                }
                else if (role.Id != Guid.Parse($"30000000-0000-4000-8000-{seed.Index:D12}"))
                {
                    throw new InvalidOperationException("A reserved seed role already exists with a different identity.");
                }
                db.Memberships.Add(new TenantMembership { TenantId = tenant, UserId = id, DisplayName = seed.Name });
                db.UserRoles.Add(new TenantUserRole { TenantId = tenant, UserId = id, RoleId = role.Id });
            }
            db.AuditLogs.Add(new AuditLog { TenantId = seed.Tenant, Action = "user.seed", TargetId = id,
                Outcome = "success", CorrelationId = "explicit-seed" });
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        Console.WriteLine("Seed accounts verified; existing accounts and passwords were not changed.");
    }

    private sealed record Seed(int Index, string Alias, string Name, string SecretKey, Guid? Tenant, string? Role, string[] Permissions);
}
