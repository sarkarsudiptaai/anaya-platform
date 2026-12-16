# Anaya Backend — Run & Verify Pack

Prepared 2026-11-17 (17:01 IST) for the SQL schema delivered the same day
(`~/workspace/your_files/anaya-backend-framework/`, 16 files, 155 tables).
Babi runs the SQL himself against his own PostgreSQL — this pack is only the
run order, the checks, and what to paste back if anything fails.

## 1. Before you run — one thing to know

**The DDL itself will run clean even with M01 unsigned.** The known trap is
not at DDL time, it is at first-data time:

- `catalog.skus.base_uom_id` is `NOT NULL REFERENCES uoms(id)`
  (`sql/02_catalog.sql`, line 85). The files contain **zero INSERTs**, so
  `psql -f` will succeed. The NOT NULL only bites when you first insert a SKU:
  you must insert at least one row into `catalog.uoms` first, or make the
  column nullable until the UoM values (RQ-08) are signed in M01.
- Same pattern elsewhere, structure only: variant tables exist but no variant
  SKUs are named (RQ-06); subcontractor tables exist but no subcontractor is
  named (17.8); `finance.gl_accounts` is structure only (D-4 deferred to
  Phase 6); `customer.customers` is structure only (D-3, Phase 5).
- PostgreSQL 13 or newer is required (`gen_random_uuid()` is built-in from 13).

## 2. Run — all 16, in any order (no cross-database dependencies by design)

```bash
for svc in identity catalog pricing procurement production inventory warehouse \
           pos orders returns customer finance gst planning exceptions integration; do
  createdb anaya_$svc
done
psql -d anaya_identity    -f sql/01_identity.sql
psql -d anaya_identity    -f sql/01b_identity_auth.sql
psql -d anaya_catalog     -f sql/02_catalog.sql
psql -d anaya_pricing     -f sql/03_pricing.sql
psql -d anaya_procurement -f sql/04_procurement.sql
psql -d anaya_production  -f sql/05_production.sql
psql -d anaya_inventory   -f sql/06_inventory.sql
psql -d anaya_warehouse   -f sql/07_warehouse.sql
psql -d anaya_pos         -f sql/08_pos.sql
psql -d anaya_orders      -f sql/09_orders.sql
psql -d anaya_returns     -f sql/10_returns.sql
psql -d anaya_customer    -f sql/11_customer.sql
psql -d anaya_finance     -f sql/12_finance.sql
psql -d anaya_gst         -f sql/13_gst.sql
psql -d anaya_planning    -f sql/14_planning.sql
psql -d anaya_exceptions  -f sql/15_exceptions.sql
psql -d anaya_integration -f sql/16_integration.sql
```

Reporting (service 16 in the numbering, port 5016) has no SQL file — it is
MongoDB collections (`sales_daily`, `stock_snapshots`, `kpi_values`,
`report_runs`, `forecast_accuracy`, `customer_360`, `anomaly_summary`),
projected from Postgres events by the ReportingSync worker (not built yet).

## 3. Verify — expected counts per database

Run in each database (or loop it):

```sql
SELECT count(*) FROM information_schema.tables
 WHERE table_schema NOT IN ('pg_catalog','information_schema');
```

Expected table counts (from the delivered files, verified by count):

| DB | Tables | DB | Tables |
|----|--------|----|--------|
| anaya_identity | 16 | anaya_pos | 9 |
| anaya_catalog | 11 | anaya_orders | 10 |
| anaya_pricing | 9 | anaya_returns | 7 |
| anaya_procurement | 10 | anaya_customer | 7 |
| anaya_production | 14 | anaya_finance | 11 |
| anaya_inventory | 11 | anaya_gst | 8 |
| anaya_warehouse | 10 | anaya_planning | 8 |
| | | anaya_exceptions | 8 |
| | | anaya_integration | 8 |

**Total: 157** (corrected 2026-12-13: identity is 14 from
`01_identity.sql` + 2 from `01b_identity_auth.sql` — `user_identities`,
`refresh_tokens`; this table previously said 14 / 155 and §2 omitted
`01b`). Every database should also contain `outbox_events` and
`inbox_events` (32 of the 157, two per service, by design).

Spot checks worth one minute:

```sql
-- quantities only, no money, in the inventory ledger
SELECT column_name FROM information_schema.columns
 WHERE table_name = 'inventory_ledger';
-- should show no amount / money / price column
```

## 4. If a file fails — paste this back to Rio

- The file name (e.g. `02_catalog.sql`), the full `psql` error text, and your
  PostgreSQL version (`SELECT version();`).
- Do not edit the file to work around it first — the fix may need to go into
  the conventions as well, so all 16 files stay consistent.

## 5. What is NOT in this pack (next step, needs your go-ahead)

No .NET code exists yet — the README describes the solution tree
(gateway + shared kernel/contracts + 17 services + workers + docker-compose +
Helm) but no `.sln`, service project, or `docker-compose.yml` has been built.
Per your planning file, Step 3 is "framework first": one service template,
then one module end-to-end through the full path before any business module
starts. The natural first candidate is Catalog (port 5002, `02_catalog.sql`),
since Master Data is Phase 1. Say the word and Rio builds that template.
