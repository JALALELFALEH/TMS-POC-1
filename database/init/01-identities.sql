\set ON_ERROR_STOP on
\set VERBOSITY terse
\getenv migration_password POC_DB_MIGRATION_PASSWORD
\getenv runtime_password POC_DB_RUNTIME_PASSWORD

BEGIN;

CREATE ROLE tmspro_poc_migration LOGIN PASSWORD :'migration_password';
CREATE ROLE tmspro_poc_runtime LOGIN PASSWORD :'runtime_password';

REVOKE ALL ON DATABASE tmspro_poc01 FROM PUBLIC;
REVOKE CONNECT ON DATABASE postgres, template1 FROM PUBLIC;
REVOKE ALL ON SCHEMA public FROM PUBLIC;

GRANT CONNECT ON DATABASE tmspro_poc01 TO tmspro_poc_migration, tmspro_poc_runtime;
CREATE SCHEMA tmspro AUTHORIZATION tmspro_poc_migration;
GRANT USAGE ON SCHEMA tmspro TO tmspro_poc_runtime;

ALTER ROLE tmspro_poc_migration IN DATABASE tmspro_poc01 SET search_path TO tmspro;
ALTER ROLE tmspro_poc_runtime IN DATABASE tmspro_poc01 SET search_path TO tmspro;

COMMIT;
