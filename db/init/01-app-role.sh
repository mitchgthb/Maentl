#!/usr/bin/env bash
# Creates the restricted role the API connects as.
#
# Why: PostgreSQL superusers and table owners can bypass row-level security. The API
# therefore never connects as the owner. maentl_app can read and write rows, but cannot
# change the schema, cannot bypass RLS and cannot create roles or databases.
#
# Runs automatically on a fresh Postgres container (docker-entrypoint-initdb.d) and in CI.
# Needs: POSTGRES_USER, POSTGRES_DB, APP_DB_PASSWORD (and PGHOST/PGPASSWORD when remote).
set -euo pipefail

: "${APP_DB_PASSWORD:?APP_DB_PASSWORD must be set}"

psql -v ON_ERROR_STOP=1 \
     --username "$POSTGRES_USER" \
     --dbname "$POSTGRES_DB" \
     --set app_password="$APP_DB_PASSWORD" \
     --set owner="$POSTGRES_USER" \
     --set dbname="$POSTGRES_DB" <<'SQL'
SELECT 'CREATE ROLE maentl_app LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'maentl_app') \gexec
ALTER ROLE maentl_app WITH PASSWORD :'app_password';

GRANT CONNECT ON DATABASE :"dbname" TO maentl_app;
GRANT USAGE ON SCHEMA public TO maentl_app;
-- Tables and sequences the owner creates later (migrations) are usable by the app role.
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO maentl_app;
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO maentl_app;
-- And those that already exist.
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO maentl_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO maentl_app;
-- The audit log: add and read only (the migration SessionsPasskeysAuditChain does the same).
SELECT 'REVOKE ALL ON "AuditEvents" FROM maentl_app; GRANT SELECT, INSERT ON "AuditEvents" TO maentl_app;'
WHERE to_regclass('public."AuditEvents"') IS NOT NULL \gexec
SQL
