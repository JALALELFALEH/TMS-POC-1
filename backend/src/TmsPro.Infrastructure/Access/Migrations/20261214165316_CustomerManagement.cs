using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TmsPro.Infrastructure.Access.Migrations
{
    /// <inheritdoc />
    public partial class CustomerManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clients",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, collation: "C"),
                    CompanyName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    Phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    BillingAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TaxIdentifier = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clients", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("ck_clients_company_name", "length(btrim(\"CompanyName\")) > 0");
                    table.CheckConstraint("ck_clients_reference", "(\"Reference\" COLLATE \"C\") ~ '^[A-Z0-9][A-Z0-9._-]*$'");
                    table.CheckConstraint("ck_clients_version", " \"ConcurrencyVersion\" BETWEEN 1 AND 9007199254740991 ");
                    table.ForeignKey(
                        name: "FK_clients_tenants_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "tmspro",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_clients_TenantId_CompanyName_Id",
                schema: "tmspro",
                table: "clients",
                columns: new[] { "TenantId", "CompanyName", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_clients_TenantId_IsActive_Reference_Id",
                schema: "tmspro",
                table: "clients",
                columns: new[] { "TenantId", "IsActive", "Reference", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_clients_TenantId_Reference",
                schema: "tmspro",
                table: "clients",
                columns: new[] { "TenantId", "Reference" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE tmspro.clients ENABLE ROW LEVEL SECURITY;
                ALTER TABLE tmspro.clients FORCE ROW LEVEL SECURITY;
                CREATE POLICY client_tenant_scope ON tmspro.clients TO tmspro_poc_runtime, tmspro_poc_migration
                    USING ("TenantId" = (SELECT tmspro.active_tenant_id()))
                    WITH CHECK ("TenantId" = (SELECT tmspro.active_tenant_id()));
                REVOKE ALL ON tmspro.clients FROM PUBLIC;
                GRANT SELECT, INSERT ON tmspro.clients TO tmspro_poc_runtime;
                GRANT UPDATE ("Reference", "CompanyName", "Email", "Phone", "BillingAddress", "TaxIdentifier",
                    "IsActive", "UpdatedAtUtc", "ConcurrencyVersion") ON tmspro.clients TO tmspro_poc_runtime;

                INSERT INTO tmspro.permissions ("Code") VALUES
                    ('clients.read'), ('clients.create'), ('clients.update'), ('clients.activate'), ('clients.deactivate');

                -- Backfill built-in administrators even for inactive tenants. These narrowly scoped
                -- policies exist only inside this migration transaction and never apply to runtime.
                CREATE POLICY client_admin_backfill ON tmspro.roles FOR SELECT TO tmspro_poc_migration
                    USING ("IsAdministrator");
                CREATE POLICY client_grant_backfill ON tmspro.role_permissions FOR INSERT TO tmspro_poc_migration
                    WITH CHECK ("PermissionCode" IN
                        ('clients.read','clients.create','clients.update','clients.activate','clients.deactivate'));
                INSERT INTO tmspro.role_permissions ("TenantId", "RoleId", "PermissionCode")
                SELECT r."TenantId", r."Id", new_permission.code
                FROM tmspro.roles r
                CROSS JOIN (VALUES ('clients.read'), ('clients.create'), ('clients.update'),
                                   ('clients.activate'), ('clients.deactivate')) AS new_permission(code)
                WHERE r."IsAdministrator";
                DROP POLICY client_grant_backfill ON tmspro.role_permissions;
                DROP POLICY client_admin_backfill ON tmspro.roles;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Customer data must not be dropped by a downgrade; use a verified isolated restore.");
        }
    }
}
