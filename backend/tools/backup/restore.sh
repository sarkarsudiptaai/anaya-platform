#!/usr/bin/env bash
# Anaya restore (2027-01-02 GTM slice). DESTRUCTIVE: drops and recreates
# each database from its .dump. Guarded: requires ANAYA_RESTORE_CONFIRM=YES
# and refuses if any service port 5000-5017 answers (stop services first).
# Usage: ANAYA_RESTORE_CONFIRM=YES ./restore.sh ./backups/<timestamp>
# Env: PGHOST PGPORT PGUSER PGPASSWORD MONGO_URI
set -euo pipefail
SRC="${1:?usage: restore.sh <backup-dir>}"
[ "${ANAYA_RESTORE_CONFIRM:-}" = "YES" ] || {
  echo "Refusing: set ANAYA_RESTORE_CONFIRM=YES after reading docs/BACKUP_RESTORE.md" >&2; exit 2; }
for port in $(seq 5000 5017); do
  if (echo > "/dev/tcp/127.0.0.1/$port") 2>/dev/null; then
    echo "Refusing: something is listening on port $port — stop all Anaya services first." >&2; exit 2
  fi
done
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-anaya}"
[ -f "$SRC/SHA256SUMS" ] && (cd "$SRC" && (sha256sum -c SHA256SUMS || shasum -a 256 -c SHA256SUMS))
for dump in "$SRC"/anaya_*.dump; do
  db="$(basename "$dump" .dump)"
  echo "restore $db"
  psql -d postgres -v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS $db WITH (FORCE)" >/dev/null
  psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $db" >/dev/null
  pg_restore -d "$db" --no-owner "$dump"
done
if [ -d "$SRC/mongo" ]; then
  command -v mongorestore >/dev/null || { echo "mongorestore missing — Mongo NOT restored" >&2; exit 1; }
  mongorestore --uri="${MONGO_URI:-mongodb://localhost:27017}" --drop "$SRC/mongo"
fi
echo "restore complete. Run tools/migrate/migrate.sh to apply any newer schema appends, then start services."
