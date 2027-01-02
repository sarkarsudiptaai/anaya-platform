#!/bin/sh
# First-boot init for the shared postgres container (gap scan 2027-01-02:
# compose previously created only anaya_catalog, so 14 services booted
# against databases that did not exist). Runs once, on an empty volume,
# via /docker-entrypoint-initdb.d. Creates every service database and
# applies its numbered SQL file from ../sql (mounted read-only at
# /anaya-sql). Identity has its own container + init-identity.sh;
# Reporting is MongoDB. Schema stays SQL-managed, never EF migrations.
set -e

apply() {
    db="$1"; file="$2"
    echo "anaya-init: $db <- $file"
    psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$db" \
        -f "/anaya-sql/00_schema_version.sql" -f "/anaya-sql/$file"
    psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$db" \
        -c "INSERT INTO public.schema_version (file_name) VALUES ('$file') ON CONFLICT (file_name) DO NOTHING;"
}

for pair in \
    "anaya_pricing 03_pricing.sql" \
    "anaya_procurement 04_procurement.sql" \
    "anaya_production 05_production.sql" \
    "anaya_inventory 06_inventory.sql" \
    "anaya_warehouse 07_warehouse.sql" \
    "anaya_pos 08_pos.sql" \
    "anaya_orders 09_orders.sql" \
    "anaya_returns 10_returns.sql" \
    "anaya_customer 11_customer.sql" \
    "anaya_finance 12_finance.sql" \
    "anaya_gst 13_gst.sql" \
    "anaya_planning 14_planning.sql" \
    "anaya_exceptions 15_exceptions.sql" \
    "anaya_integration 16_integration.sql"
do
    set -- $pair
    psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
        -c "CREATE DATABASE $1;"
    apply "$1" "$2"
done

# anaya_catalog already exists (POSTGRES_DB); just apply its schema.
apply anaya_catalog 02_catalog.sql
echo "anaya-init: all 15 databases on this container ready."
