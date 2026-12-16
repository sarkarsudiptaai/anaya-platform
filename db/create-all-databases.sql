-- ============================================================
-- Anaya Platform — create all 16 databases + run all schemas
-- One script, run once, from this db\ folder:
--
--   psql -h localhost -p 5432 -U anaya -d postgres -f create-all-databases.sql
--
-- Before the first run, one-time, as the postgres superuser:
--   ALTER ROLE anaya CREATEDB;
-- (so the anaya role can create its own databases; everything
--  then ends up owned by anaya, which is what the services use.)
--
-- IMPORTANT: the schema files are NOT idempotent (CREATE TABLE
-- without IF NOT EXISTS). Run this against fresh/empty databases.
-- If anaya_identity already has its schema from an earlier run,
-- comment out the two identity \i lines below before running,
-- or the script stops there (ON_ERROR_STOP is on, by design).
--
-- Reporting (5016) has no database here — it is MongoDB.
-- ============================================================

\set ON_ERROR_STOP on

-- 1. Create the 16 databases (skips any that already exist)
SELECT 'CREATE DATABASE anaya_identity    OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_identity')\gexec
SELECT 'CREATE DATABASE anaya_catalog     OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_catalog')\gexec
SELECT 'CREATE DATABASE anaya_pricing     OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_pricing')\gexec
SELECT 'CREATE DATABASE anaya_procurement OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_procurement')\gexec
SELECT 'CREATE DATABASE anaya_production  OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_production')\gexec
SELECT 'CREATE DATABASE anaya_inventory   OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_inventory')\gexec
SELECT 'CREATE DATABASE anaya_warehouse   OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_warehouse')\gexec
SELECT 'CREATE DATABASE anaya_pos         OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_pos')\gexec
SELECT 'CREATE DATABASE anaya_orders      OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_orders')\gexec
SELECT 'CREATE DATABASE anaya_returns     OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_returns')\gexec
SELECT 'CREATE DATABASE anaya_customer    OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_customer')\gexec
SELECT 'CREATE DATABASE anaya_finance     OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_finance')\gexec
SELECT 'CREATE DATABASE anaya_gst         OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_gst')\gexec
SELECT 'CREATE DATABASE anaya_planning    OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_planning')\gexec
SELECT 'CREATE DATABASE anaya_exceptions  OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_exceptions')\gexec
SELECT 'CREATE DATABASE anaya_integration OWNER anaya' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'anaya_integration')\gexec

-- 2. Run each schema file into its own database, one after another
\c anaya_identity
\i sql/01_identity.sql
\i sql/01b_identity_auth.sql

\c anaya_catalog
\i sql/02_catalog.sql

\c anaya_pricing
\i sql/03_pricing.sql

\c anaya_procurement
\i sql/04_procurement.sql

\c anaya_production
\i sql/05_production.sql

\c anaya_inventory
\i sql/06_inventory.sql

\c anaya_warehouse
\i sql/07_warehouse.sql

\c anaya_pos
\i sql/08_pos.sql

\c anaya_orders
\i sql/09_orders.sql

\c anaya_returns
\i sql/10_returns.sql

\c anaya_customer
\i sql/11_customer.sql

\c anaya_finance
\i sql/12_finance.sql

\c anaya_gst
\i sql/13_gst.sql

\c anaya_planning
\i sql/14_planning.sql

\c anaya_exceptions
\i sql/15_exceptions.sql

\c anaya_integration
\i sql/16_integration.sql

-- Done. Verify table counts per database against LOCAL_RUN_GUIDE.md §2
-- (identity 16 incl. 01b, 157 total). db\RUN_AND_VERIFY.md was corrected
-- 2026-12-13 to the same numbers; older copies say identity 14 / 155.
