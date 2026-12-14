using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace TmsPro.Infrastructure.Migrations;

[DbContext(typeof(PocDbContext))]
internal sealed class PocDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    // This model is frozen for migration 20261214132100.
    internal static void BuildInitialModel(ModelBuilder model)
    {
        model.HasAnnotation("ProductVersion", "10.0.16")
            .HasAnnotation("Relational:MaxIdentifierLength", 63).UseIdentityByDefaultColumns();

        const string tenant = "TmsPro.Modules.Tenancy.Tenant";
        const string record = "TmsPro.Modules.Tenancy.TenantIsolationRecord";
        const string link = "TmsPro.Modules.Tenancy.TenantIsolationLink";

        model.Entity(tenant, entity =>
        {
            entity.ToTable("tenants", "tmspro");
            entity.Property<Guid>("Id").HasColumnType("uuid").HasColumnName("id").ValueGeneratedNever();
            entity.Property<string>("Code").IsRequired().HasMaxLength(40).HasColumnType("character varying(40)").HasColumnName("code");
            entity.Property<string>("Name").IsRequired().HasMaxLength(200).HasColumnType("character varying(200)").HasColumnName("name");
            entity.Property<bool>("IsActive").HasColumnType("boolean").HasColumnName("is_active");
            entity.Property<DateTime>("CreatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("created_at_utc");
            entity.Property<DateTime>("UpdatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("updated_at_utc");
            entity.HasKey("Id").HasName("pk_tenants");
            entity.HasIndex("Code").IsUnique().HasDatabaseName("ux_tenants_code");
        });
        model.Entity(record, entity =>
        {
            entity.ToTable("tenant_isolation_records", "tmspro");
            entity.Property<Guid>("TenantId").HasColumnType("uuid").HasColumnName("tenant_id");
            entity.Property<Guid>("Id").HasColumnType("uuid").HasColumnName("id").ValueGeneratedNever();
            entity.Property<string>("Reference").IsRequired().HasMaxLength(100).HasColumnType("character varying(100)").HasColumnName("reference");
            entity.Property<string>("Description").IsRequired().HasColumnType("text").HasColumnName("description");
            entity.Property<DateTime>("CreatedAtUtc").HasColumnType("timestamp with time zone").HasColumnName("created_at_utc");
            entity.HasKey("TenantId", "Id").HasName("pk_tenant_isolation_records");
            entity.HasIndex("TenantId", "Reference").IsUnique().HasDatabaseName("ux_tenant_isolation_records_tenant_reference");
            entity.HasOne(tenant).WithMany().HasForeignKey("TenantId").OnDelete(DeleteBehavior.Restrict)
                .IsRequired().HasConstraintName("fk_isolation_records_tenants");
        });
        model.Entity(link, entity =>
        {
            entity.ToTable("tenant_isolation_links", "tmspro");
            entity.Property<Guid>("TenantId").HasColumnType("uuid").HasColumnName("tenant_id");
            entity.Property<Guid>("Id").HasColumnType("uuid").HasColumnName("id").ValueGeneratedNever();
            entity.Property<Guid>("RecordId").HasColumnType("uuid").HasColumnName("record_id");
            entity.HasKey("TenantId", "Id").HasName("pk_tenant_isolation_links");
            entity.HasIndex("TenantId", "RecordId").HasDatabaseName("ix_isolation_links_tenant_record");
            entity.HasOne(record).WithMany().HasForeignKey("TenantId", "RecordId").OnDelete(DeleteBehavior.Restrict)
                .IsRequired().HasConstraintName("fk_isolation_links_tenant_record");
        });
    }
}
