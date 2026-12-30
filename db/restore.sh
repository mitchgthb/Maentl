#!/usr/bin/env bash
# Puts a backup of backup.sh back into an EMPTY database, all of it or nothing.
#   APP_DB_PASSWORD=... ./restore.sh midiora.dump
# Connects with the usual PGHOST, PGUSER, PGPASSWORD and PGDATABASE, as the owner of the database. Use the same name for
# the owner as before. Afterwards: "dotnet Maentl.WebApi.dll after-restore", and only then start the API (README, Backups).
set -euo pipefail

file="${1:?Give the name of the backup}"
: "${APP_DB_PASSWORD:?APP_DB_PASSWORD must be set}"
(cd "$(dirname "$file")" && sha256sum -c -s "$(basename "$file").sha256") || { echo "This is not the file that was backed up. Nothing was changed." >&2; exit 1; }

sql() { psql -X -q -v ON_ERROR_STOP=1 "$@"; }
if [ "$(sql -Atc "SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r'")" != 0 ]; then
    echo "This database is not empty. Nothing was changed." >&2; exit 1
fi

# The role of the API is not part of a backup. Its standard rights on new tables must be gone while restoring: the
# restored audit log would get them too, and the API could change it. The backup brings those standard rights back itself.
sql --set app_password="$APP_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE maentl_app LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'maentl_app') \gexec
ALTER ROLE maentl_app WITH PASSWORD :'app_password';
SELECT format('GRANT CONNECT ON DATABASE %I TO maentl_app', current_database()) \gexec
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM maentl_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM maentl_app;
SQL

pg_restore --exit-on-error --single-transaction --dbname="${PGDATABASE:-$PGUSER}" "$file"

# The rules that keep firms apart and the audit log whole came back with the data.
wrong="$(sql -At <<'SQL'
SELECT 'the API can change the audit log' WHERE has_table_privilege('maentl_app', '"AuditEvents"', 'UPDATE,DELETE,TRUNCATE');
SELECT 'the API cannot use ' || relname FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r'
    AND NOT has_table_privilege('maentl_app', oid, 'SELECT');
SELECT 'no row-level security on ' || c.relname FROM pg_class c JOIN pg_policy p ON p.polrelid = c.oid
    WHERE NOT (c.relrowsecurity AND c.relforcerowsecurity) GROUP BY c.relname;
SELECT 'there are no rules for firms at all' WHERE NOT EXISTS (SELECT FROM pg_policy);
SQL
)"
[ -z "$wrong" ] || { echo "Do not use this database: $wrong" >&2; exit 1; }
sql -c 'ANALYZE'
echo "Restored. Next: after-restore, then start the API."
