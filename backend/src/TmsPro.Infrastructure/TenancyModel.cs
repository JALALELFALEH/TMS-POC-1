using Microsoft.EntityFrameworkCore;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure;

internal static class TenancyModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants", "tmspro");
            entity.HasKey(row => row.Id).HasName("pk_tenants");
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.Code).HasColumnName("code").HasMaxLength(40).IsRequired();
            entity.Property(row => row.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(row => row.IsActive).HasColumnName("is_active");
            entity.Property(row => row.CreatedAtUtc).HasColumnName("created_at_utc");
            entity.Property(row => row.UpdatedAtUtc).HasColumnName("updated_at_utc");
            entity.HasIndex(row => row.Code).IsUnique().HasDatabaseName("ux_tenants_code");
        });

        model.Entity<TenantIsolationRecord>(entity =>
        {
            entity.ToTable("tenant_isolation_records", "tmspro");
            entity.HasKey(row => new { row.TenantId, row.Id }).HasName("pk_tenant_isolation_records");
            entity.Property(row => row.TenantId).HasColumnName("tenant_id");
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.Reference).HasColumnName("reference").HasMaxLength(100).IsRequired();
            entity.Property(row => row.Description).HasColumnName("description").IsRequired();
            entity.Property(row => row.CreatedAtUtc).HasColumnName("created_at_utc");
            entity.HasIndex(row => new { row.TenantId, row.Reference }).IsUnique()
                .HasDatabaseName("ux_tenant_isolation_records_tenant_reference");
            entity.HasOne<Tenant>().WithMany().HasForeignKey(row => row.TenantId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_isolation_records_tenants");
        });

        model.Entity<TenantIsolationLink>(entity =>
        {
            entity.ToTable("tenant_isolation_links", "tmspro");
            entity.HasKey(row => new { row.TenantId, row.Id }).HasName("pk_tenant_isolation_links");
            entity.Property(row => row.TenantId).HasColumnName("tenant_id");
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.RecordId).HasColumnName("record_id");
            entity.HasIndex(row => new { row.TenantId, row.RecordId }).HasDatabaseName("ix_isolation_links_tenant_record");
            entity.HasOne<TenantIsolationRecord>().WithMany().HasForeignKey(row => new { row.TenantId, row.RecordId })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_isolation_links_tenant_record");
        });
    }
}
