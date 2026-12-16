using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TmsPro.Infrastructure.Customers;
using TmsPro.Infrastructure.Invoices;
using TmsPro.Infrastructure.Payments;
using TmsPro.Modules.Payments;
using TmsPro.Modules.Customers;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure.Access;

internal sealed class ApplicationUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
}

internal sealed class PlatformAdministrator
{
    public Guid UserId { get; set; }
}

internal sealed class TenantMembership
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

internal sealed class TenantRole
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public bool IsAdministrator { get; set; }
}

internal sealed class Permission
{
    public string Code { get; set; } = "";
}

internal sealed class TenantRolePermission
{
    public Guid TenantId { get; set; }
    public Guid RoleId { get; set; }
    public string PermissionCode { get; set; } = "";
}

internal sealed class TenantUserRole
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
}

internal sealed class AuthenticationSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

internal sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ActorId { get; set; }
    public Guid? TenantId { get; set; }
    public string Action { get; set; } = "";
    public Guid? TargetId { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public string Outcome { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public string? FeatureCode { get; set; }
    public string? PreviousValue { get; set; }
    public string? NewValue { get; set; }
}

internal sealed class AccessDb(DbContextOptions<AccessDb> options) : IdentityUserContext<ApplicationUser, Guid>(options)
{
    internal DbSet<PlatformAdministrator> PlatformAdministrators => Set<PlatformAdministrator>();
    internal DbSet<TenantMembership> Memberships => Set<TenantMembership>();
    internal DbSet<TenantRole> Roles => Set<TenantRole>();
    internal DbSet<Permission> Permissions => Set<Permission>();
    internal DbSet<TenantRolePermission> RolePermissions => Set<TenantRolePermission>();
    internal DbSet<TenantUserRole> UserRoles => Set<TenantUserRole>();
    internal DbSet<AuthenticationSession> Sessions => Set<AuthenticationSession>();
    internal DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    internal DbSet<FeatureDefinition> Features => Set<FeatureDefinition>();
    internal DbSet<FeatureDependency> FeatureDependencies => Set<FeatureDependency>();
    internal DbSet<FeaturePermission> FeaturePermissions => Set<FeaturePermission>();
    internal DbSet<TenantFeature> TenantFeatures => Set<TenantFeature>();
    internal DbSet<Customer> Clients => Set<Customer>();
    internal Guid? CustomerTenantId { get; set; }
    internal DbSet<Invoice> Invoices => Set<Invoice>();
    internal DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    internal DbSet<InvoiceReceipt> InvoiceReceipts => Set<InvoiceReceipt>();
    internal DbSet<InvoiceApprovalEvent> InvoiceApprovalEvents => Set<InvoiceApprovalEvent>();
    internal Guid? InvoiceTenantId { get; set; }
    internal DbSet<Payment> Payments => Set<Payment>();
    internal DbSet<PaymentReceipt> PaymentReceipts => Set<PaymentReceipt>();
    internal Guid? PaymentTenantId { get; set; }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema("tmspro");
        model.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users");
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasIndex(row => row.NormalizedEmail).IsUnique();
        });
        model.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        model.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        model.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");

        model.Entity<Tenant>().ToTable("tenants", "tmspro", table => table.ExcludeFromMigrations())
            .Ignore(row => row.Code).Ignore(row => row.Name).Ignore(row => row.IsActive)
            .Ignore(row => row.CreatedAtUtc).Ignore(row => row.UpdatedAtUtc)
            .Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();

        model.Entity<PlatformAdministrator>(entity =>
        {
            entity.ToTable("platform_administrators");
            entity.HasKey(row => row.UserId);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TenantMembership>(entity =>
        {
            entity.ToTable("memberships");
            entity.HasKey(row => new { row.TenantId, row.UserId });
            entity.Property(row => row.DisplayName).HasMaxLength(120);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(row => row.TenantId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TenantRole>(entity =>
        {
            entity.ToTable("roles");
            entity.HasKey(row => new { row.TenantId, row.Id });
            entity.Property(row => row.Name).HasMaxLength(100);
            entity.Property(row => row.NormalizedName).HasMaxLength(100);
            entity.Property(row => row.IsAdministrator).HasDefaultValue(false);
            entity.HasIndex(row => new { row.TenantId, row.NormalizedName }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(row => row.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Permission>(entity =>
        {
            entity.ToTable("permissions");
            entity.HasKey(row => row.Code);
            entity.Property(row => row.Code).HasMaxLength(64);
        });
        model.Entity<TenantRolePermission>(entity =>
        {
            entity.ToTable("role_permissions");
            entity.HasKey(row => new { row.TenantId, row.RoleId, row.PermissionCode });
            entity.HasOne<TenantRole>().WithMany().HasForeignKey(row => new { row.TenantId, row.RoleId });
            entity.HasOne<Permission>().WithMany().HasForeignKey(row => row.PermissionCode);
        });
        model.Entity<TenantUserRole>(entity =>
        {
            entity.ToTable("user_roles");
            entity.HasKey(row => new { row.TenantId, row.UserId, row.RoleId });
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(row => new { row.TenantId, row.UserId });
            entity.HasOne<TenantRole>().WithMany().HasForeignKey(row => new { row.TenantId, row.RoleId });
        });
        model.Entity<AuthenticationSession>(entity =>
        {
            entity.ToTable("sessions");
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.UserId);
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(row => new { row.TenantId, row.UserId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => row.ExpiresAt);
        });
        model.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_log");
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.Property(row => row.Action).HasMaxLength(64);
            entity.Property(row => row.Outcome).HasMaxLength(16);
            entity.Property(row => row.CorrelationId).HasMaxLength(128);
            entity.HasIndex(row => new { row.TenantId, row.OccurredAt });
        });
        CommercialModel.Configure(model);
        CustomerModel.Configure(model);
        InvoiceModel.Configure(model);
        InvoiceApprovalEvent.Configure(model);
        PaymentModel.Configure(model);
        model.Entity<Payment>().HasQueryFilter(row => PaymentTenantId.HasValue && row.TenantId == PaymentTenantId);
        model.Entity<PaymentReceipt>().HasQueryFilter(row => PaymentTenantId.HasValue && row.TenantId == PaymentTenantId);
        model.Entity<Customer>().HasQueryFilter(row => CustomerTenantId.HasValue && row.TenantId == CustomerTenantId);
        model.Entity<Invoice>().HasQueryFilter(row => InvoiceTenantId.HasValue && row.TenantId == InvoiceTenantId);
        model.Entity<InvoiceLine>().HasQueryFilter(row => InvoiceTenantId.HasValue && row.TenantId == InvoiceTenantId);
        model.Entity<InvoiceReceipt>().HasQueryFilter(row => InvoiceTenantId.HasValue && row.TenantId == InvoiceTenantId);
    }

    [DbFunction("member_tenant_name", "tmspro")]
    public static string? MemberTenantName(Guid tenantId) => throw new NotSupportedException();
}
