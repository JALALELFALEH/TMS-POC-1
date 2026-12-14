using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TmsPro.Infrastructure.Migrations;

[DbContext(typeof(PocDbContext))]
[Migration("20261214132100_InitialTenancy")]
public sealed class InitialTenancy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE tmspro.tenants (
                id uuid CONSTRAINT pk_tenants PRIMARY KEY,
                code varchar(40) NOT NULL,
                name varchar(200) NOT NULL,
                is_active boolean NOT NULL,
                created_at_utc timestamptz NOT NULL,
                updated_at_utc timestamptz NOT NULL
            );
            CREATE UNIQUE INDEX ux_tenants_code ON tmspro.tenants (code);

            INSERT INTO tmspro.tenants (id, code, name, is_active, created_at_utc, updated_at_utc)
            VALUES ('10000000-0000-4000-8000-000000000001', 'ENT-A', 'Entreprise A', true,
                    '2026-01-01 00:00:00Z', '2026-01-01 00:00:00Z'),
                   ('10000000-0000-4000-8000-000000000002', 'ENT-B', 'Entreprise B', true,
                    '2026-01-01 00:00:00Z', '2026-01-01 00:00:00Z');

            CREATE TABLE tmspro.tenant_isolation_records (
                tenant_id uuid NOT NULL,
                id uuid NOT NULL,
                reference varchar(100) NOT NULL,
                description text NOT NULL,
                created_at_utc timestamptz NOT NULL,
                CONSTRAINT pk_tenant_isolation_records PRIMARY KEY (tenant_id, id),
                CONSTRAINT fk_isolation_records_tenants FOREIGN KEY (tenant_id)
                    REFERENCES tmspro.tenants (id) ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX ux_tenant_isolation_records_tenant_reference
                ON tmspro.tenant_isolation_records (tenant_id, reference);

            CREATE TABLE tmspro.tenant_isolation_links (
                tenant_id uuid NOT NULL,
                id uuid NOT NULL,
                record_id uuid NOT NULL,
                CONSTRAINT pk_tenant_isolation_links PRIMARY KEY (tenant_id, id),
                CONSTRAINT fk_isolation_links_tenant_record FOREIGN KEY (tenant_id, record_id)
                    REFERENCES tmspro.tenant_isolation_records (tenant_id, id) ON DELETE RESTRICT
            );
            CREATE INDEX ix_isolation_links_tenant_record ON tmspro.tenant_isolation_links (tenant_id, record_id);

            CREATE FUNCTION tmspro.active_tenant_id()
            RETURNS uuid
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path TO pg_catalog
            AS $$
                SELECT id FROM tmspro.tenants
                WHERE is_active AND id = CASE
                    WHEN pg_input_is_valid(current_setting('app.tenant_id', true), 'uuid')
                    THEN current_setting('app.tenant_id', true)::uuid
                END
            $$;
            REVOKE ALL ON FUNCTION tmspro.active_tenant_id() FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION tmspro.active_tenant_id() TO tmspro_poc_runtime;
            REVOKE ALL ON tmspro.tenants FROM PUBLIC, tmspro_poc_runtime;

            ALTER TABLE tmspro.tenant_isolation_records ENABLE ROW LEVEL SECURITY;
            ALTER TABLE tmspro.tenant_isolation_records FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON tmspro.tenant_isolation_records TO tmspro_poc_runtime
                USING (tenant_id = (SELECT tmspro.active_tenant_id()))
                WITH CHECK (tenant_id = (SELECT tmspro.active_tenant_id()));
            REVOKE ALL ON tmspro.tenant_isolation_records FROM PUBLIC;
            GRANT SELECT, INSERT, DELETE, UPDATE (reference, description)
                ON tmspro.tenant_isolation_records TO tmspro_poc_runtime;

            ALTER TABLE tmspro.tenant_isolation_links ENABLE ROW LEVEL SECURITY;
            ALTER TABLE tmspro.tenant_isolation_links FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON tmspro.tenant_isolation_links TO tmspro_poc_runtime
                USING (tenant_id = (SELECT tmspro.active_tenant_id()))
                WITH CHECK (tenant_id = (SELECT tmspro.active_tenant_id()));
            REVOKE ALL ON tmspro.tenant_isolation_links FROM PUBLIC;
            GRANT SELECT, INSERT, DELETE ON tmspro.tenant_isolation_links TO tmspro_poc_runtime;
            """);
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => PocDbContextModelSnapshot.BuildInitialModel(modelBuilder);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the verified backup to a separate database rather than dropping tenant data.");
}
