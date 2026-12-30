#!/usr/bin/env bash
# Everything in the database in a few lines per table: the rows (as a hash), and all rules, rights and functions.
set -euo pipefail
tables="$(psql -X -Atc "SELECT quote_ident(relname) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r' ORDER BY 1")"
while read -r table; do
    psql -X -Atc "SELECT '$table', count(*), md5(coalesce(string_agg(md5(t::text), '' ORDER BY md5(t::text)), '')) FROM public.$table t" </dev/null
done <<< "$tables"
psql -X -Atc "SELECT sequencename, last_value FROM pg_sequences ORDER BY 1"
psql -X -Atc "SELECT rolname, rolsuper, rolbypassrls, rolcreaterole, rolcreatedb, rolinherit FROM pg_roles WHERE rolname LIKE 'maentl%' ORDER BY 1"
# After a restore PostgreSQL writes some checks with other brackets and casts, which mean the same.
pg_dump --schema-only | grep -v '^\\\(un\)\?restrict ' | sed -E '/ CHECK /{s/::(character varying|text)(\[\])?//g; s/[()]//g}'
