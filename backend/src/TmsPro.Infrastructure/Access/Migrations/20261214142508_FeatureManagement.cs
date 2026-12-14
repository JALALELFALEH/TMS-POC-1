using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TmsPro.Infrastructure.Access.Migrations
{
    /// <inheritdoc />
    public partial class FeatureManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FeatureCode",
                schema: "tmspro",
                table: "audit_log",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NewValue",
                schema: "tmspro",
                table: "audit_log",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousValue",
                schema: "tmspro",
                table: "audit_log",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "features",
                schema: "tmspro",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsImplemented = table.Column<bool>(type: "boolean", nullable: false),
                    ConfigurationSchemaVersion = table.Column<int>(type: "integer", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_features", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "feature_dependencies",
                schema: "tmspro",
                columns: table => new
                {
                    FeatureId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequiredFeatureId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feature_dependencies", x => new { x.FeatureId, x.RequiredFeatureId });
                    table.CheckConstraint("ck_feature_dependency_not_self", "\"FeatureId\" <> \"RequiredFeatureId\"");
                    table.ForeignKey(
                        name: "FK_feature_dependencies_features_FeatureId",
                        column: x => x.FeatureId,
                        principalSchema: "tmspro",
                        principalTable: "features",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_feature_dependencies_features_RequiredFeatureId",
                        column: x => x.RequiredFeatureId,
                        principalSchema: "tmspro",
                        principalTable: "features",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "feature_permissions",
                schema: "tmspro",
                columns: table => new
                {
                    FeatureId = table.Column<Guid>(type: "uuid", nullable: false),
                    PermissionCode = table.Column<string>(type: "character varying(64)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feature_permissions", x => new { x.FeatureId, x.PermissionCode });
                    table.ForeignKey(
                        name: "FK_feature_permissions_features_FeatureId",
                        column: x => x.FeatureId,
                        principalSchema: "tmspro",
                        principalTable: "features",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_feature_permissions_permissions_PermissionCode",
                        column: x => x.PermissionCode,
                        principalSchema: "tmspro",
                        principalTable: "permissions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tenant_features",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FeatureId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    ConfigurationLimit = table.Column<int>(type: "integer", nullable: true),
                    ConfigurationSchemaVersion = table.Column<int>(type: "integer", nullable: true),
                    GrantedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenant_features", x => new { x.TenantId, x.FeatureId });
                    table.CheckConstraint("ck_tenant_feature_configuration", "(\"ConfigurationLimit\" IS NULL AND \"ConfigurationSchemaVersion\" IS NULL)\nOR (\"ConfigurationLimit\" IS NOT NULL AND \"ConfigurationSchemaVersion\" IS NOT NULL\n    AND \"ConfigurationSchemaVersion\" = 1 AND \"ConfigurationLimit\" BETWEEN 1 AND 10000)");
                    table.CheckConstraint("ck_tenant_feature_version", "\"Version\" > 0");
                    table.ForeignKey(
                        name: "FK_tenant_features_features_FeatureId",
                        column: x => x.FeatureId,
                        principalSchema: "tmspro",
                        principalTable: "features",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_features_tenants_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "tmspro",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_features_users_GrantedByUserId",
                        column: x => x.GrantedByUserId,
                        principalSchema: "tmspro",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tenant_features_users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "tmspro",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_feature_dependencies_RequiredFeatureId",
                schema: "tmspro",
                table: "feature_dependencies",
                column: "RequiredFeatureId");

            migrationBuilder.CreateIndex(
                name: "IX_feature_permissions_PermissionCode",
                schema: "tmspro",
                table: "feature_permissions",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "IX_features_Code",
                schema: "tmspro",
                table: "features",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tenant_features_FeatureId",
                schema: "tmspro",
                table: "tenant_features",
                column: "FeatureId");

            migrationBuilder.CreateIndex(
                name: "IX_tenant_features_GrantedByUserId",
                schema: "tmspro",
                table: "tenant_features",
                column: "GrantedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_tenant_features_UpdatedByUserId",
                schema: "tmspro",
                table: "tenant_features",
                column: "UpdatedByUserId");
            CommercialSql.Apply(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Recover using a verified archive restored to a separate database.");
    }
}
