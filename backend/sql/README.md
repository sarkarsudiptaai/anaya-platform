# sql/ — schema files bundled with the template

Verbatim copies of seventeen files from `anaya-backend-framework/sql/`, so the
Identity, Catalog, Pricing, Procurement, Production, Inventory, Warehouse,
POS, Orders, Returns, Customer, Finance, GST, Planning, Exceptions and
Integration exit checks run from a fresh extraction of this zip alone — no
framework folder alongside is needed:

- `01_identity.sql` — 14 tables for `anaya_identity`
- `01b_identity_auth.sql` — `user_identities` + `refresh_tokens` (16 tables total)
- `02_catalog.sql` — 11 tables for `anaya_catalog`
- `03_pricing.sql` — 9 tables for `anaya_pricing` (added 2026-12-04: PRICING_EXIT_CHECK.md already told Babi it was bundled, but the zip did not contain it — fixed at source, md5-verified identical to the framework copy)
- `04_procurement.sql` — 10 tables for `anaya_procurement` (added 2026-12-04 with the Procurement exit check; includes the inbox-status fix — RECEIVED, not PENDING — applied to the framework file the same day)
- `05_production.sql` — 14 tables for `anaya_production` (added 2026-12-04 with the Production exit check)
- `06_inventory.sql` — 11 tables for `anaya_inventory` (added 2026-12-04 with the Inventory exit check; the template copy was missing until then — the framework copy was there all along, md5-verified identical)
- `06_inventory.sql` — 11 tables for `anaya_inventory` (added 2026-12-04 with the Inventory exit check; includes the store-gap fix's `store_id` on work_orders in 05 — the framework and template copies of 05 are md5-identical)
- `07_warehouse.sql` — 10 tables for `anaya_warehouse` (added 2026-12-04 with the Warehouse exit check)
- `08_pos.sql` — 9 tables for `anaya_pos` (added 2026-12-04 with the POS exit check)
- `09_orders.sql` — 10 tables for `anaya_orders` (added 2026-12-04 with the Orders exit check)
- `10_returns.sql` — 7 tables for `anaya_returns` (added 2026-12-04 with the Returns exit check)
- `11_customer.sql` — 7 tables for `anaya_customer` (added 2026-12-04 with the Customer exit check)
- `12_finance.sql` — 11 tables for `anaya_finance` (added 2026-12-04 with the Finance exit check)
- `13_gst.sql` — 8 tables for `anaya_gst` (added 2026-12-04 with the GST exit check)
- `14_planning.sql` — 8 tables for `anaya_planning` (added 2026-12-04 with the Planning exit check)
- `15_exceptions.sql` — 8 tables for `anaya_exceptions` (added 2026-12-04 with the Exceptions exit check)
- `16_integration.sql` — 8 tables for `anaya_integration` (added 2026-12-04 with the Integration exit check)

The framework folder remains the canonical source: do not edit these copies.
If a schema changes there, re-copy the file here and refresh the zip.
Only the schemas the sixteen exit checks need are bundled; other services'
SQL stays in the framework folder until their exit check is written.
Reporting (5016) has no SQL file — it is MongoDB (see CONVENTIONS.md).
