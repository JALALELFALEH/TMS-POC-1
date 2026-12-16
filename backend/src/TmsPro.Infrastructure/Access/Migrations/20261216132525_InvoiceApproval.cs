using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TmsPro.Infrastructure.Access.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tenant_feature_configuration",
                schema: "tmspro",
                table: "tenant_features");

            migrationBuilder.AddColumn<decimal>(
                name: "ApprovalThresholdMad",
                schema: "tmspro",
                table: "tenant_features",
                type: "numeric",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "invoice_approval_events",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    PolicyVersion = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    IsApproval = table.Column<bool>(type: "boolean", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    TotalIncludingTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_approval_events", x => new { x.TenantId, x.InvoiceId, x.Revision, x.PolicyVersion, x.IsApproval });
                    table.CheckConstraint("ck_invoice_approval_event", "\"Revision\" > 0 AND \"TotalIncludingTax\" > 0\nAND \"PolicyVersion\" COLLATE \"C\" ~ '^[1-9][0-9]*(:[1-9][0-9]*){3}$'");
                    table.ForeignKey(
                        name: "FK_invoice_approval_events_invoices_TenantId_InvoiceId",
                        columns: x => new { x.TenantId, x.InvoiceId },
                        principalSchema: "tmspro",
                        principalTable: "invoices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_invoice_approval_events_memberships_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalSchema: "tmspro",
                        principalTable: "memberships",
                        principalColumns: new[] { "TenantId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_tenant_feature_approval_threshold",
                schema: "tmspro",
                table: "tenant_features",
                sql: "\"ApprovalThresholdMad\" IS NULL OR\n(\"ConfigurationLimit\" IS NULL AND \"ConfigurationSchemaVersion\" IS NOT NULL AND \"ConfigurationSchemaVersion\" = 1\n    AND \"ApprovalThresholdMad\" > 0 AND \"ApprovalThresholdMad\" <= 99999999999999999.99\n    AND scale(\"ApprovalThresholdMad\") <= 2)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tenant_feature_configuration",
                schema: "tmspro",
                table: "tenant_features",
                sql: "(\"ConfigurationLimit\" IS NULL AND \"ConfigurationSchemaVersion\" IS NULL)\nOR (\"ConfigurationLimit\" IS NOT NULL AND \"ConfigurationSchemaVersion\" IS NOT NULL\n    AND \"ConfigurationSchemaVersion\" = 1 AND \"ConfigurationLimit\" BETWEEN 1 AND 10000)\nOR (\"ConfigurationLimit\" IS NULL AND \"ConfigurationSchemaVersion\" IS NOT NULL AND \"ConfigurationSchemaVersion\" = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_invoice_approval_events_TenantId_ActorId",
                schema: "tmspro",
                table: "invoice_approval_events",
                columns: new[] { "TenantId", "ActorId" });
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION tmspro.validate_feature_configuration() RETURNS trigger
                LANGUAGE plpgsql SET search_path TO pg_catalog AS $$
                DECLARE code text; version integer;
                BEGIN
                    SELECT f."Code",f."ConfigurationSchemaVersion" INTO code,version
                    FROM tmspro.features f WHERE f."Id"=NEW."FeatureId";
                    IF NEW."ConfigurationSchemaVersion" IS DISTINCT FROM version OR
                       (code='INVOICE_APPROVAL' AND (NEW."ConfigurationLimit" IS NOT NULL OR
                           (NEW."IsEnabled" AND NEW."ApprovalThresholdMad" IS NULL))) OR
                       (code IS DISTINCT FROM 'INVOICE_APPROVAL' AND (NEW."ApprovalThresholdMad" IS NOT NULL OR
                           (version IS NOT NULL AND NEW."ConfigurationLimit" IS NULL))) THEN
                        RAISE EXCEPTION 'Configuration does not match feature schema' USING ERRCODE='23514';
                    END IF;
                    RETURN NEW;
                END $$;
                GRANT UPDATE ("ApprovalThresholdMad") ON tmspro.tenant_features TO tmspro_poc_runtime;

                INSERT INTO tmspro.features
                VALUES ('40000000-0000-4000-8000-000000000005','INVOICE_APPROVAL','Approbation des factures',
                    'Approbation indépendante des factures selon un seuil TTC en MAD.',true,true,1,now(),now());
                INSERT INTO tmspro.permissions ("Code") VALUES ('invoices.approve');
                INSERT INTO tmspro.feature_permissions ("FeatureId","PermissionCode")
                SELECT "Id",'invoices.approve' FROM tmspro.features WHERE "Code"='INVOICE_APPROVAL';
                INSERT INTO tmspro.feature_dependencies ("FeatureId","RequiredFeatureId")
                SELECT a."Id",i."Id" FROM tmspro.features a CROSS JOIN tmspro.features i
                WHERE a."Code"='INVOICE_APPROVAL' AND i."Code"='INVOICING';
                CREATE POLICY p9_admin_read ON tmspro.roles FOR SELECT TO tmspro_poc_migration USING ("IsAdministrator");
                CREATE POLICY p9_admin_grant ON tmspro.role_permissions FOR INSERT TO tmspro_poc_migration
                    WITH CHECK ("PermissionCode"='invoices.approve');
                INSERT INTO tmspro.role_permissions ("TenantId","RoleId","PermissionCode")
                SELECT "TenantId","Id",'invoices.approve' FROM tmspro.roles WHERE "IsAdministrator";
                DROP POLICY p9_admin_grant ON tmspro.role_permissions;
                DROP POLICY p9_admin_read ON tmspro.roles;

                ALTER TABLE tmspro.invoice_approval_events ENABLE ROW LEVEL SECURITY;
                ALTER TABLE tmspro.invoice_approval_events FORCE ROW LEVEL SECURITY;
                REVOKE ALL ON tmspro.invoice_approval_events FROM PUBLIC,tmspro_poc_runtime;
                CREATE POLICY invoice_approval_scope ON tmspro.invoice_approval_events TO tmspro_poc_runtime,tmspro_poc_migration
                USING ("TenantId"=(SELECT tmspro.active_tenant_id()))
                WITH CHECK ("TenantId"=(SELECT tmspro.active_tenant_id()) AND "ActorId"=(SELECT tmspro.request_actor_id()));
                GRANT SELECT,INSERT ON tmspro.invoice_approval_events TO tmspro_poc_runtime;

                CREATE FUNCTION tmspro.guard_invoice_approval_event() RETURNS trigger
                LANGUAGE plpgsql SET search_path=pg_catalog AS $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM tmspro.invoices i WHERE ("TenantId","Id")=(NEW."TenantId",NEW."InvoiceId")
                        AND "Status"='Draft' AND "ConcurrencyVersion"=NEW."Revision"
                        AND "TotalIncludingTax"=NEW."TotalIncludingTax") THEN
                        RAISE EXCEPTION 'Approval requires the exact draft revision' USING ERRCODE='23514';
                    END IF;
                    IF NEW."IsApproval" AND NOT EXISTS (SELECT FROM tmspro.invoice_approval_events s
                        WHERE (s."TenantId",s."InvoiceId",s."Revision",s."PolicyVersion")=
                              (NEW."TenantId",NEW."InvoiceId",NEW."Revision",NEW."PolicyVersion")
                          AND NOT s."IsApproval" AND s."ActorId"<>NEW."ActorId"
                          AND s."TotalIncludingTax"=NEW."TotalIncludingTax") THEN
                        RAISE EXCEPTION 'Approval requires an independent submitter' USING ERRCODE='23514';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER invoice_approval_guard BEFORE INSERT ON tmspro.invoice_approval_events
                FOR EACH ROW EXECUTE FUNCTION tmspro.guard_invoice_approval_event();
                REVOKE ALL ON FUNCTION tmspro.guard_invoice_approval_event() FROM PUBLIC;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Approval is forward-only; do not discard committed approval history.");
        }
    }
}
