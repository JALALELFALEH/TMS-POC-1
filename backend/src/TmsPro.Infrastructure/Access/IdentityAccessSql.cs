using Microsoft.EntityFrameworkCore.Migrations;

namespace TmsPro.Infrastructure.Access;

internal static class IdentityAccessSql
{
    internal static void Apply(MigrationBuilder migration)
    {
        migration.Sql("""
            INSERT INTO tmspro.permissions ("Code") VALUES
                ('tenant.profile.read'), ('users.read'), ('users.create'), ('users.update'),
                ('users.disable'), ('roles.read'), ('roles.create'), ('roles.update'), ('roles.assign'),
                ('isolation_records.read'), ('isolation_records.create');

            CREATE FUNCTION tmspro.request_actor_id() RETURNS uuid
            LANGUAGE sql STABLE SET search_path TO pg_catalog AS $$
                SELECT CASE WHEN pg_input_is_valid(current_setting('app.actor_id', true), 'uuid')
                    THEN current_setting('app.actor_id', true)::uuid END
            $$;
            REVOKE ALL ON FUNCTION tmspro.request_actor_id() FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION tmspro.request_actor_id() TO tmspro_poc_runtime;

            ALTER TABLE tmspro.memberships ENABLE ROW LEVEL SECURITY;
            ALTER TABLE tmspro.memberships FORCE ROW LEVEL SECURITY;
            CREATE POLICY membership_resolution ON tmspro.memberships FOR SELECT
                TO tmspro_poc_runtime, tmspro_poc_migration
                USING ("UserId" = (SELECT tmspro.request_actor_id()) AND "IsActive");

            CREATE FUNCTION tmspro.member_tenant_name(tenant uuid) RETURNS text
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO pg_catalog AS $$
                SELECT t.name FROM tmspro.tenants t
                JOIN tmspro.memberships m ON m."TenantId" = t.id
                WHERE t.id = tenant AND t.is_active
                    AND m."IsActive" AND m."UserId" = tmspro.request_actor_id()
            $$;
            REVOKE ALL ON FUNCTION tmspro.member_tenant_name(uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION tmspro.member_tenant_name(uuid) TO tmspro_poc_runtime;

            GRANT SELECT, INSERT, UPDATE ON tmspro.users TO tmspro_poc_runtime;
            GRANT SELECT, INSERT, UPDATE, DELETE ON tmspro.user_claims TO tmspro_poc_runtime;
            GRANT SELECT ON tmspro.platform_administrators, tmspro.permissions TO tmspro_poc_runtime;
            GRANT SELECT, INSERT, UPDATE ("TenantId", "RevokedAt") ON tmspro.sessions TO tmspro_poc_runtime;
            GRANT INSERT ON tmspro.audit_log TO tmspro_poc_runtime;
            GRANT SELECT, INSERT, UPDATE ("DisplayName", "IsActive") ON tmspro.memberships TO tmspro_poc_runtime;
            GRANT SELECT, INSERT ("TenantId", "Id", "Name", "NormalizedName") ON tmspro.roles TO tmspro_poc_runtime;
            GRANT SELECT, INSERT, DELETE ON tmspro.role_permissions, tmspro.user_roles TO tmspro_poc_runtime;

            CREATE FUNCTION tmspro.revoke_disabled_user() RETURNS trigger
            LANGUAGE plpgsql SECURITY DEFINER SET search_path TO pg_catalog AS $$
            BEGIN
                UPDATE tmspro.sessions SET "RevokedAt" = statement_timestamp()
                    WHERE "UserId" = NEW."Id" AND "RevokedAt" IS NULL;
                INSERT INTO tmspro.audit_log ("Id", "Action", "TargetId", "OccurredAt", "Outcome", "CorrelationId")
                    VALUES (gen_random_uuid(), 'account.disable', NEW."Id", statement_timestamp(), 'success', 'database'),
                           (gen_random_uuid(), 'session.revoke', NEW."Id", statement_timestamp(), 'success', 'database');
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION tmspro.revoke_disabled_user() FROM PUBLIC;
            CREATE TRIGGER revoke_disabled_user AFTER UPDATE OF "IsActive" ON tmspro.users
                FOR EACH ROW WHEN (OLD."IsActive" AND NOT NEW."IsActive")
                EXECUTE FUNCTION tmspro.revoke_disabled_user();
            """);

        foreach (var table in new[] { "memberships", "roles", "role_permissions", "user_roles" })
        {
            migration.Sql($"""
                ALTER TABLE tmspro.{table} ENABLE ROW LEVEL SECURITY;
                ALTER TABLE tmspro.{table} FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_scope ON tmspro.{table} TO tmspro_poc_runtime, tmspro_poc_migration
                    USING ("TenantId" = (SELECT tmspro.active_tenant_id()))
                    WITH CHECK ("TenantId" = (SELECT tmspro.active_tenant_id()));
                """);
        }
    }
}
