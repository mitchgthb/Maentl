#!/usr/bin/env bash
# Makes a backup of the whole database in one file, and proves that the file can be read back.
#   ./backup.sh midiora.dump
# Connects with the usual PGHOST, PGUSER, PGPASSWORD and PGDATABASE. The user must be allowed to read past row-level
# security (superuser or BYPASSRLS); without that pg_dump stops with an error, and never writes half a backup.
# The file holds everybody's data: only on encrypted storage. Not in it, and needed for a restore: the certificate of the
# server's keys (DataProtection:Certificate) and the file with anchors of the audit log (Audit:AnchorFile).
set -euo pipefail

file="${1:?Give the name of the file to write}"
[ ! -e "$file" ] || { echo "$file exists already: a backup is never written over." >&2; exit 1; }
umask 077
trap 'rm -f "$file.part"' EXIT

pg_dump --format=custom --compress=9 --file="$file.part"
pg_restore --file=/dev/null "$file.part"   # reads all of it, up to the last row
mv "$file.part" "$file"
(cd "$(dirname "$file")" && sha256sum "$(basename "$file")" > "$(basename "$file").sha256")
echo "Backup made: $(wc -c < "$file") bytes"
