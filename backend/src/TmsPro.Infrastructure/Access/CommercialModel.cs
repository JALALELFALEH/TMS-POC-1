using Microsoft.EntityFrameworkCore;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure.Access;

internal static class CommercialModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<FeatureDefinition>(entity =>
        {
            entity.ToTable("features");
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Code).HasMaxLength(64);
            entity.Property(item => item.Name).HasMaxLength(120);
            entity.HasIndex(item => item.Code).IsUnique();
        });
        model.Entity<FeatureDependency>(entity =>
        {
            entity.ToTable("feature_dependencies", table =>
                table.HasCheckConstraint("ck_feature_dependency_not_self", "\"FeatureId\" <> \"RequiredFeatureId\""));
            entity.HasKey(item => new { item.FeatureId, item.RequiredFeatureId });
            entity.HasOne<FeatureDefinition>().WithMany().HasForeignKey(item => item.FeatureId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FeatureDefinition>().WithMany().HasForeignKey(item => item.RequiredFeatureId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<FeaturePermission>(entity =>
        {
            entity.ToTable("feature_permissions");
            entity.HasKey(item => new { item.FeatureId, item.PermissionCode });
            entity.HasOne<FeatureDefinition>().WithMany().HasForeignKey(item => item.FeatureId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Permission>().WithMany().HasForeignKey(item => item.PermissionCode).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TenantFeature>(entity =>
        {
            entity.ToTable("tenant_features", table =>
            {
                table.HasCheckConstraint("ck_tenant_feature_version", "\"Version\" > 0");
                table.HasCheckConstraint("ck_tenant_feature_configuration", """
                    ("ConfigurationLimit" IS NULL AND "ConfigurationSchemaVersion" IS NULL)
                    OR ("ConfigurationLimit" IS NOT NULL AND "ConfigurationSchemaVersion" IS NOT NULL
                        AND "ConfigurationSchemaVersion" = 1 AND "ConfigurationLimit" BETWEEN 1 AND 10000)
                    OR ("ConfigurationLimit" IS NULL AND "ConfigurationSchemaVersion" IS NOT NULL AND "ConfigurationSchemaVersion" = 1)
                    """);
                table.HasCheckConstraint("ck_tenant_feature_approval_threshold", """
                    "ApprovalThresholdMad" IS NULL OR
                    ("ConfigurationLimit" IS NULL AND "ConfigurationSchemaVersion" IS NOT NULL AND "ConfigurationSchemaVersion" = 1
                        AND "ApprovalThresholdMad" > 0 AND "ApprovalThresholdMad" <= 99999999999999999.99
                        AND scale("ApprovalThresholdMad") <= 2)
                    """);
            });
            entity.HasKey(item => new { item.TenantId, item.FeatureId });
            entity.Property(item => item.Version).IsConcurrencyToken();
            entity.Property(item => item.ApprovalThresholdMad).HasColumnType("numeric");
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FeatureDefinition>().WithMany().HasForeignKey(item => item.FeatureId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.GrantedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AuditLog>(entity =>
        {
            entity.Property(item => item.FeatureCode).HasMaxLength(64);
            entity.Property(item => item.PreviousValue).HasColumnType("jsonb");
            entity.Property(item => item.NewValue).HasColumnType("jsonb");
        });
    }
}
