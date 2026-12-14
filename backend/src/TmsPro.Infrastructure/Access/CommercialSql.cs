using Microsoft.EntityFrameworkCore.Migrations;

namespace TmsPro.Infrastructure.Access;

internal static class CommercialSql
{
    internal static void Apply(MigrationBuilder migration)
    {
        migration.Sql("""
            INSERT INTO tmspro.features ("Id","Code","Name","Description","IsActive","IsImplemented",
                "ConfigurationSchemaVersion","CreatedAtUtc","UpdatedAtUtc")
            VALUES
              ('40000000-0000-4000-8000-000000000001','INVOICING','Invoicing','Invoice management (future capability)',true,false,NULL,now(),now()),
              ('40000000-0000-4000-8000-000000000002','PAYMENTS','Payments','Payment recording (future capability)',true,false,NULL,now(),now()),
              ('40000000-0000-4000-8000-000000000003','PARTIAL_PAYMENTS','Partial payments','Partial payment recording (future capability)',true,false,NULL,now(),now()),
              ('40000000-0000-4000-8000-000000000004','POC_CONFIGURABLE_ACTION','Configurable test action','Local POC only: record a quantity subject to a company limit.',true,true,1,now(),now());

            CREATE FUNCTION tmspro.reject_feature_cycle() RETURNS trigger
            LANGUAGE plpgsql SET search_path TO pg_catalog AS $$
            DECLARE old_feature uuid; old_parent uuid;
            BEGIN
                PERFORM pg_advisory_xact_lock(310301);
                IF current_setting('transaction_isolation') NOT IN ('read committed','read uncommitted') THEN
                    RAISE EXCEPTION 'Change dependencies at read committed isolation' USING ERRCODE = '23514';
                END IF;
                IF TG_OP = 'UPDATE' THEN
                    old_feature := OLD."FeatureId";
                    old_parent := OLD."RequiredFeatureId";
                END IF;
                IF EXISTS (
                    WITH RECURSIVE parents(id) AS (
                        SELECT NEW."RequiredFeatureId"
                        UNION
                        SELECT d."RequiredFeatureId" FROM parents p
                        JOIN tmspro.feature_dependencies d ON d."FeatureId" = p.id
                        WHERE old_feature IS NULL OR (d."FeatureId",d."RequiredFeatureId") <> (old_feature,old_parent)
                    )
                    SELECT 1 FROM parents WHERE id = NEW."FeatureId"
                ) THEN
                    RAISE EXCEPTION 'Feature dependency would create a cycle' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION tmspro.reject_feature_cycle() FROM PUBLIC;
            CREATE TRIGGER reject_feature_cycle BEFORE INSERT OR UPDATE ON tmspro.feature_dependencies
                FOR EACH ROW EXECUTE FUNCTION tmspro.reject_feature_cycle();

            INSERT INTO tmspro.feature_dependencies ("FeatureId","RequiredFeatureId") VALUES
              ('40000000-0000-4000-8000-000000000002','40000000-0000-4000-8000-000000000001'),
              ('40000000-0000-4000-8000-000000000003','40000000-0000-4000-8000-000000000002');
            INSERT INTO tmspro.permissions ("Code") VALUES ('poc_configurable_action.execute');
            INSERT INTO tmspro.feature_permissions ("FeatureId","PermissionCode")
                VALUES ('40000000-0000-4000-8000-000000000004','poc_configurable_action.execute');

            DO $$
            DECLARE tid uuid;
            BEGIN
                FOR tid IN SELECT id FROM tmspro.tenants WHERE is_active AND code IN ('ENT-A','ENT-B')
                LOOP
                    PERFORM set_config('app.tenant_id',tid::text,true);
                    INSERT INTO tmspro.role_permissions ("TenantId","RoleId","PermissionCode")
                        SELECT "TenantId","Id",'poc_configurable_action.execute'
                        FROM tmspro.roles WHERE "TenantId"=tid AND ("IsAdministrator" OR "Id"='30000000-0000-4000-8000-000000000003');
                END LOOP;
                PERFORM set_config('app.tenant_id','',true);
            END $$;

            CREATE FUNCTION tmspro.is_platform_actor() RETURNS boolean
            LANGUAGE sql STABLE SET search_path TO pg_catalog AS $$
                SELECT coalesce(current_setting('app.commercial_admin',true)='on',false) AND EXISTS (
                    SELECT 1 FROM tmspro.platform_administrators p
                    JOIN tmspro.users u ON u."Id"=p."UserId"
                    WHERE p."UserId"=tmspro.request_actor_id() AND u."IsActive"
                )
            $$;
            REVOKE ALL ON FUNCTION tmspro.is_platform_actor() FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION tmspro.is_platform_actor() TO tmspro_poc_runtime;

            ALTER TABLE tmspro.tenant_features ENABLE ROW LEVEL SECURITY;
            ALTER TABLE tmspro.tenant_features FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_entitlement_read ON tmspro.tenant_features FOR SELECT TO tmspro_poc_runtime
                USING ("TenantId" = (SELECT tmspro.active_tenant_id()));
            CREATE POLICY platform_entitlements ON tmspro.tenant_features TO tmspro_poc_runtime, tmspro_poc_migration
                USING ((SELECT tmspro.is_platform_actor()))
                WITH CHECK ((SELECT tmspro.is_platform_actor())
                    AND "UpdatedByUserId"=(SELECT tmspro.request_actor_id()));
            GRANT SELECT ON tmspro.features,tmspro.feature_dependencies,tmspro.feature_permissions TO tmspro_poc_runtime;
            GRANT SELECT, INSERT, UPDATE ("IsEnabled","ConfigurationLimit","ConfigurationSchemaVersion",
                "GrantedByUserId","UpdatedByUserId","UpdatedAtUtc","Version")
                ON tmspro.tenant_features TO tmspro_poc_runtime;

            CREATE FUNCTION tmspro.validate_feature_configuration() RETURNS trigger
            LANGUAGE plpgsql SET search_path TO pg_catalog AS $$
            BEGIN
                IF NEW."ConfigurationSchemaVersion" IS DISTINCT FROM (
                    SELECT "ConfigurationSchemaVersion" FROM tmspro.features WHERE "Id"=NEW."FeatureId")
                THEN
                    RAISE EXCEPTION 'Configuration does not match feature schema' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION tmspro.validate_feature_configuration() FROM PUBLIC;
            CREATE TRIGGER validate_feature_configuration BEFORE INSERT OR UPDATE ON tmspro.tenant_features
                FOR EACH ROW EXECUTE FUNCTION tmspro.validate_feature_configuration();

            CREATE FUNCTION tmspro.platform_companies(target uuid)
            RETURNS TABLE ("Id" uuid,"Code" text,"Name" text,"IsActive" boolean,"CreatedAtUtc" timestamptz,"UpdatedAtUtc" timestamptz)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO pg_catalog AS $$
                SELECT t.id,t.code::text,t.name::text,t.is_active,t.created_at_utc,t.updated_at_utc
                FROM tmspro.tenants t WHERE (target IS NULL OR t.id=target) AND tmspro.is_platform_actor()
            $$;

            CREATE FUNCTION tmspro.platform_company_create(target uuid, company_code text, company_name text, admin_email text)
            RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER
            SET search_path TO pg_catalog AS $$
            DECLARE admin_id uuid; admin_role uuid := gen_random_uuid();
                previous_scope text := current_setting('app.tenant_id',true);
            BEGIN
                IF NOT tmspro.is_platform_actor() THEN
                    RAISE EXCEPTION 'Platform operator required' USING ERRCODE = '42501';
                END IF;
                SELECT u."Id" INTO admin_id FROM tmspro.users u WHERE u."NormalizedEmail"=admin_email AND u."IsActive"
                    AND NOT EXISTS (SELECT 1 FROM tmspro.platform_administrators p WHERE p."UserId"=u."Id");
                IF admin_id IS NULL THEN RETURN false; END IF;
                INSERT INTO tmspro.tenants(id,code,name,is_active,created_at_utc,updated_at_utc)
                    VALUES(target,company_code,company_name,true,now(),now());
                PERFORM set_config('app.tenant_id',target::text,true);
                INSERT INTO tmspro.memberships("TenantId","UserId","DisplayName","IsActive")
                    VALUES(target,admin_id,'Tenant administrator',true);
                INSERT INTO tmspro.roles("TenantId","Id","Name","NormalizedName","IsAdministrator")
                    VALUES(target,admin_role,'TenantAdministrator','TENANTADMINISTRATOR',true);
                INSERT INTO tmspro.role_permissions("TenantId","RoleId","PermissionCode")
                    SELECT target,admin_role,"Code" FROM tmspro.permissions;
                INSERT INTO tmspro.user_roles("TenantId","UserId","RoleId") VALUES(target,admin_id,admin_role);
                PERFORM set_config('app.tenant_id',coalesce(previous_scope,''),true);
                RETURN true;
            END
            $$;

            CREATE FUNCTION tmspro.platform_company_update(target uuid, company_code text, company_name text, active boolean)
            RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path TO pg_catalog AS $$
            BEGIN
                IF NOT tmspro.is_platform_actor() THEN
                    RAISE EXCEPTION 'Platform operator required' USING ERRCODE = '42501';
                END IF;
                UPDATE tmspro.tenants SET code=coalesce(company_code,code), name=coalesce(company_name,name),
                    is_active=coalesce(active,is_active), updated_at_utc=now() WHERE id=target;
                RETURN FOUND;
            END
            $$;

            CREATE FUNCTION tmspro.platform_feature_update(feature_code text, active boolean)
            RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path TO pg_catalog AS $$
            BEGIN
                IF NOT tmspro.is_platform_actor() THEN
                    RAISE EXCEPTION 'Platform operator required' USING ERRCODE = '42501';
                END IF;
                UPDATE tmspro.features SET "IsActive"=active, "UpdatedAtUtc"=now() WHERE "Code"=feature_code;
                RETURN FOUND;
            END
            $$;

            CREATE FUNCTION tmspro.platform_commercial_history(target uuid)
            RETURNS TABLE ("Id" uuid,"ActorId" uuid,"Actor" text,"TenantId" uuid,"FeatureCode" text,"Action" text,
                "OccurredAt" timestamptz,"Outcome" text,"CorrelationId" text,"PreviousValue" text,"NewValue" text)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO pg_catalog AS $$
                SELECT a."Id",a."ActorId",u."Email"::text,a."TenantId",a."FeatureCode"::text,a."Action"::text,
                    a."OccurredAt",a."Outcome"::text,a."CorrelationId"::text,a."PreviousValue"::text,a."NewValue"::text
                FROM tmspro.audit_log a LEFT JOIN tmspro.users u ON u."Id"=a."ActorId"
                WHERE tmspro.is_platform_actor() AND a."Action" LIKE 'commercial.%'
                    AND (target IS NULL OR a."TenantId"=target)
                ORDER BY a."OccurredAt" DESC,a."Id" DESC LIMIT 100
            $$;

            REVOKE ALL ON FUNCTION tmspro.platform_companies(uuid),
                tmspro.platform_company_create(uuid,text,text,text), tmspro.platform_company_update(uuid,text,text,boolean),
                tmspro.platform_feature_update(text,boolean), tmspro.platform_commercial_history(uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION tmspro.platform_companies(uuid),
                tmspro.platform_company_create(uuid,text,text,text), tmspro.platform_company_update(uuid,text,text,boolean),
                tmspro.platform_feature_update(text,boolean), tmspro.platform_commercial_history(uuid) TO tmspro_poc_runtime;
            """);
    }
}
