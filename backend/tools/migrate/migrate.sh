#!/usr/bin/env bash
# Anaya schema migration runner (2027-01-02 GTM slice).
# Applies backend/sql files per database IN MANIFEST ORDER, records each in
# public.schema_version with its SHA-256, skips recorded files, and FAILS on
# checksum drift (a recorded file whose content changed). Safe to re-run.
# Existing databases: all SQL DDL is idempotent, so an unrecorded file on a
# populated DB is baseline-adopted - existing objects untouched, only
# missing appends created, then recorded with checksum. Never drops data.
#
# Usage:
#   PGPASSWORD=... ./migrate.sh [--dry-run] [--only anaya_identity]
# Env (no secrets in this script):
#   PGHOST (127.0.0.1, not localhost — avoids IPv6 ::1 first) PGPORT (5432) PGUSER (anaya) PGPASSWORD (required
#   unless trust auth) ANAYA_SQL_DIR (default ../../sql relative to script)
# Requires: psql, sha256sum (or shasum -a 256).
#
# Adding a schema append: create sql/<nn>_<service>_<slug>.sql (idempotent
# DDL only), add it to the manifest below AND migrate.ps1, ship both.
set -euo pipefail

DRY_RUN=0; ONLY=""
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1 ;;
    --only) ONLY="$2"; shift ;;
    *) echo "unknown arg: $1" >&2; exit 2 ;;
  esac; shift
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SQL_DIR="${ANAYA_SQL_DIR:-$SCRIPT_DIR/../../sql}"
export PGHOST="${PGHOST:-127.0.0.1}" PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-anaya}"
export PGCONNECT_TIMEOUT="${PGCONNECT_TIMEOUT:-5}"

sha() { if command -v sha256sum >/dev/null; then sha256sum "$1" | cut -d' ' -f1;
        else shasum -a 256 "$1" | cut -d' ' -f1; fi; }

# Manifest: database=file1,file2,... (00_schema_version.sql always first).
MANIFEST="
anaya_identity=00_schema_version.sql,01_identity.sql,01b_identity_auth.sql,17_identity_owner_console.sql
anaya_catalog=00_schema_version.sql,02_catalog.sql
anaya_pricing=00_schema_version.sql,03_pricing.sql
anaya_procurement=00_schema_version.sql,04_procurement.sql
anaya_production=00_schema_version.sql,05_production.sql
anaya_inventory=00_schema_version.sql,06_inventory.sql
anaya_warehouse=00_schema_version.sql,07_warehouse.sql
anaya_pos=00_schema_version.sql,08_pos.sql
anaya_orders=00_schema_version.sql,09_orders.sql
anaya_returns=00_schema_version.sql,10_returns.sql
anaya_customer=00_schema_version.sql,11_customer.sql
anaya_finance=00_schema_version.sql,12_finance.sql
anaya_gst=00_schema_version.sql,13_gst.sql
anaya_planning=00_schema_version.sql,14_planning.sql
anaya_exceptions=00_schema_version.sql,15_exceptions.sql
anaya_integration=00_schema_version.sql,16_integration.sql
"

# -w: never prompt for a password (fail fast); stdin closed so psql can
# never block reading the terminal.
psql_db() { psql -X -w -v ON_ERROR_STOP=1 -h "$PGHOST" -p "$PGPORT" -U "$PGUSER" -d "$1" -t -A "${@:2}" </dev/null; }

for line in $MANIFEST; do
  db="${line%%=*}"; files="${line#*=}"
  [ -n "$ONLY" ] && [ "$ONLY" != "$db" ] && continue
  echo "== $db"
  if [ "$DRY_RUN" = 0 ]; then
    # Create DB if missing (connect to postgres maintenance DB).
    exists="$(psql_db postgres -c "SELECT 1 FROM pg_database WHERE datname='$db'")"
    [ "$exists" = "1" ] || { echo "  creating database $db"; psql_db postgres -c "CREATE DATABASE $db" >/dev/null; }
    psql_db "$db" -f "$SQL_DIR/00_schema_version.sql" >/dev/null
    existing_tables="$(psql_db "$db" -c "SELECT count(*) FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog','information_schema') AND table_name <> 'schema_version'")"
    [ "$existing_tables" -gt 0 ] && echo "  existing schema detected ($existing_tables tables) - unrecorded files will be baseline-adopted (idempotent DDL, appends only)"
  else
    existing_tables=0
  fi
  IFS=',' read -ra list <<< "$files"
  for file in "${list[@]}"; do
    path="$SQL_DIR/$file"
    [ -f "$path" ] || { echo "  MISSING $file" >&2; exit 1; }
    sum="$(sha "$path")"
    recorded=""
    if [ "$DRY_RUN" = 0 ]; then
      recorded="$(psql_db "$db" -c "SELECT COALESCE(checksum,'') FROM public.schema_version WHERE file_name='$file'")"
      # psql prints empty when no row; distinguish via a sentinel query.
      present="$(psql_db "$db" -c "SELECT count(*) FROM public.schema_version WHERE file_name='$file'")"
      [ "$present" = "0" ] && recorded="__ABSENT__"
    else
      recorded="__ABSENT__"
    fi
    if [ "$recorded" != "__ABSENT__" ]; then
      if [ -n "$recorded" ] && [ "$recorded" != "$sum" ]; then
        echo "  DRIFT $file recorded=$recorded current=$sum — refusing. Restore the file or ship a new append." >&2
        exit 1
      fi
      echo "  skip $file (recorded)"
      continue
    fi
    if [ "$DRY_RUN" = 1 ]; then echo "  would apply $file sha256=$sum"; continue; fi
    if [ "$existing_tables" -gt 0 ]; then echo "  baseline-adopt $file (existing objects untouched, missing appends created)"; else echo "  apply $file"; fi
    # File + version record in one transaction where the DDL allows it.
    psql -X -w -v ON_ERROR_STOP=1 -h "$PGHOST" -p "$PGPORT" -U "$PGUSER" -d "$db" --single-transaction -f "$path" \
      -c "INSERT INTO public.schema_version (file_name, checksum) VALUES ('$file','$sum')
          ON CONFLICT (file_name) DO UPDATE SET checksum=EXCLUDED.checksum, applied_at=now()" </dev/null >/dev/null
  done
done
echo "migrate: done (dry-run=$DRY_RUN)"
