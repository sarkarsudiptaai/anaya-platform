#!/usr/bin/env bash
# Anaya backup (2027-01-02 GTM slice): pg_dump all 16 PostgreSQL DBs
# (custom format) + MongoDB dump (Reporting) + config manifest (names and
# schema versions only — NO secret values). See docs/BACKUP_RESTORE.md.
# Env: PGHOST PGPORT PGUSER PGPASSWORD, MONGO_URI (default
# mongodb://localhost:27017), ANAYA_BACKUP_DIR (default ./backups/<timestamp>)
set -euo pipefail
DBS="anaya_identity anaya_catalog anaya_pricing anaya_procurement anaya_production anaya_inventory anaya_warehouse anaya_pos anaya_orders anaya_returns anaya_customer anaya_finance anaya_gst anaya_planning anaya_exceptions anaya_integration"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-anaya}"
STAMP="$(date +%Y%m%d-%H%M%S)"
OUT="${ANAYA_BACKUP_DIR:-./backups/$STAMP}"
mkdir -p "$OUT"
for db in $DBS; do
  echo "pg_dump $db"
  pg_dump -d "$db" -Fc -f "$OUT/$db.dump"
done
if command -v mongodump >/dev/null; then
  echo "mongodump (reporting)"
  mongodump --uri="${MONGO_URI:-mongodb://localhost:27017}" --out="$OUT/mongo" >/dev/null
else
  echo "WARNING: mongodump not found — MongoDB (Reporting) NOT backed up" >&2
fi
{
  echo "anaya backup manifest"
  echo "created: $STAMP host: $PGHOST:$PGPORT user: $PGUSER"
  echo "databases: $DBS"
  for db in $DBS; do
    echo "[$db] schema_version:"
    psql -d "$db" -t -A -c "SELECT file_name FROM public.schema_version ORDER BY file_name" 2>/dev/null \
      | sed 's/^/  /' || echo "  (unavailable)"
  done
  echo "config keys to restore from vault/env (values never in backup):"
  echo "  Jwt__SigningKey ConnectionStrings__<Service> RabbitMQ__Password OAuth__ClientSecret Invite__* (when frozen)"
  (cd "$OUT" && sha256sum *.dump > SHA256SUMS 2>/dev/null || shasum -a 256 *.dump > SHA256SUMS)
} > "$OUT/manifest.txt"
echo "backup complete: $OUT"
