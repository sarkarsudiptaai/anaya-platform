#!/bin/sh
# First-boot init for the postgres-identity container: applies the Identity
# schema (01 + 01b auth) to anaya_identity on an empty volume. SQL files are
# mounted read-only at /anaya-sql. See init-databases.sh for the other 15.
set -e
echo "anaya-init: anaya_identity <- 01_identity.sql + 01b_identity_auth.sql + 17_identity_owner_console.sql"
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname anaya_identity \
    -f /anaya-sql/00_schema_version.sql \
    -f /anaya-sql/01_identity.sql \
    -f /anaya-sql/01b_identity_auth.sql \
    -f /anaya-sql/17_identity_owner_console.sql
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname anaya_identity \
    -c "INSERT INTO public.schema_version (file_name) VALUES ('01_identity.sql'), ('01b_identity_auth.sql'), ('17_identity_owner_console.sql') ON CONFLICT (file_name) DO NOTHING;"
echo "anaya-init: anaya_identity ready."
