using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure;

internal sealed class PocDbContext(DbContextOptions<PocDbContext> options, TenantContext tenant) : DbContext(options)
{
    private Guid? CurrentTenantId => tenant.TenantId;

    internal DbSet<TenantIsolationRecord> Records => Set<TenantIsolationRecord>();
    internal DbSet<TenantIsolationLink> Links => Set<TenantIsolationLink>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        TenancyModel.Configure(model);
        model.Entity<TenantIsolationRecord>()
            .HasQueryFilter(record => CurrentTenantId.HasValue && record.TenantId == CurrentTenantId);
        model.Entity<TenantIsolationLink>()
            .HasQueryFilter(link => CurrentTenantId.HasValue && link.TenantId == CurrentTenantId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ValidateWrites()
    {
        // Force detection even when a caller has disabled automatic change detection.
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            switch (entry.Entity)
            {
                case Tenant:
                    throw new UnauthorizedAccessException("The runtime context cannot change the tenant directory.");
                case TenantIsolationRecord:
                case TenantIsolationLink:
                    ValidateOwnership(entry);
                    break;
            }
        }
    }

    private void ValidateOwnership(EntityEntry entry)
    {
        var tenantId = tenant.RequireTenant();
        if (Database.CurrentTransaction is null)
        {
            throw new UnauthorizedAccessException("A tenant operation transaction is required.");
        }

        var ownership = entry.Property(nameof(TenantIsolationRecord.TenantId));
        if (entry.State == EntityState.Added && Equals(ownership.CurrentValue, Guid.Empty))
        {
            ownership.CurrentValue = tenantId;
        }

        if (!Equals(ownership.CurrentValue, tenantId) ||
            (entry.State != EntityState.Added && (!Equals(ownership.OriginalValue, tenantId) || ownership.IsModified)))
        {
            throw new UnauthorizedAccessException("Tenant ownership cannot be assigned to another tenant or changed.");
        }
    }
}
