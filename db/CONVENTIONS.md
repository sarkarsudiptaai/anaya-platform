# Anaya Platform — Backend Framework Conventions

PostgreSQL 16. One database per service. Reporting/BI uses MongoDB (no SQL file).

## Service inventory

| # | Service | Module | Database | Schema | Port |
|---|---------|--------|----------|--------|------|
| 1 | identity | Identity & Organisation | anaya_identity | identity | 5001 |
| 2 | catalog | Master Data — Catalog & Tax | anaya_catalog | catalog | 5002 |
| 3 | pricing | Pricing & Promotions | anaya_pricing | pricing | 5003 |
| 4 | procurement | Procurement & Suppliers | anaya_procurement | procurement | 5004 |
| 5 | production | Production / Manufacturing (Module 17) | anaya_production | production | 5005 |
| 6 | inventory | Inventory Ledger & Stock | anaya_inventory | inventory | 5006 |
| 7 | warehouse | Warehouse Operations | anaya_warehouse | warehouse | 5007 |
| 8 | pos | POS & Store Operations | anaya_pos | pos | 5008 |
| 9 | orders | Orders & Omnichannel (OMS) | anaya_orders | orders | 5009 |
| 10 | returns | Returns & Refunds | anaya_returns | returns | 5010 |
| 11 | customer | Customer & Loyalty | anaya_customer | customer | 5011 |
| 12 | finance | Finance & Accounting (GL) | anaya_finance | finance | 5012 |
| 13 | gst | GST & Reconciliation | anaya_gst | gst | 5013 |
| 14 | planning | Planning, Forecast & Replenishment | anaya_planning | planning | 5014 |
| 15 | exceptions | Exceptions, Anomaly & AI Approval | anaya_exceptions | exceptions | 5015 |
| 16 | reporting | Reporting & BI — MongoDB collections, no SQL | — | — | 5016 |
| 17 | integration | Integration Gateway | anaya_integration | integration | 5017 |

API Gateway on port 5000. RabbitMQ for events. Redis is the single central cache.

## Conventions (apply to every SQL file)

- File header comment: service, module, source docs (D5/R2/R3/R4), "Ginesys: Unknown — to verify".
- `CREATE SCHEMA IF NOT EXISTS <schema>;` then `SET search_path TO <schema>;`.
- snake_case, plural table names. PK: `id uuid PRIMARY KEY DEFAULT gen_random_uuid()`.
- Standard columns on every table: `tenant_id uuid NOT NULL`, `created_at timestamptz NOT NULL DEFAULT now()`,
  `updated_at timestamptz NOT NULL DEFAULT now()`, `created_by uuid`, `updated_by uuid`,
  `version integer NOT NULL DEFAULT 1`.
  Append-only tables (inventory_ledger, price_history, loyalty_transactions, audit_events) get
  `created_at` only — no updated_at/updated_by/version. Junction tables get id + FKs + tenant_id + created_at.
- Money: `numeric(18,2)`. Quantities: `numeric(18,4)`. Rates: `numeric(5,2)`. Timestamps: `timestamptz`.
- Status columns: `text` with `CHECK (status IN (...))` using the values given in the task brief.
- Foreign keys ONLY within the same service file. Cross-service references are plain `uuid` columns
  with a comment `-- references <service>.<table>, no FK across services`.
- Every service file ends with `outbox_events` and `inbox_events`:
  outbox — id, aggregate_type text, aggregate_id uuid, event_type text, payload jsonb NOT NULL,
  occurred_at timestamptz NOT NULL DEFAULT now(), published_at timestamptz, status text CHECK IN ('PENDING','PUBLISHED','FAILED').
  inbox — event_id text PRIMARY KEY, received_at timestamptz NOT NULL DEFAULT now(), processed_at timestamptz, status text.
- Document tables from offline/sync traffic get `idempotency_key text UNIQUE`
  (sales, purchase orders, GRNs, transfers, returns, journal entries, orders).
- Inventory ledger: quantities ONLY, never money columns. Finance journal: money only, no stock quantities.
- No INSERT seed data. DDL only. One `COMMENT ON TABLE <t> IS '...'` per table, plain words.
- Open M01 items are marked `-- TO CONFIRM:` comments: UoM values per SKU, variant SKUs (RQ-06),
  subcontractor (17.8), HSN codes, Supplier 2/3 names, loyalty customer names. Do NOT invent names, codes or values.
- Indexes: UNIQUE on business keys (codes, numbers); index on tenant_id and commonly filtered FKs.
- Do not invent vendor (Ginesys) functionality. Keep to the tables listed in the task brief.

## How to run

```bash
createdb anaya_identity   # repeat per service
psql -d anaya_identity -f sql/01_identity.sql
```

## Settled rules carried in

- Gate G1: weighted-average valuation, negative stock disallowed.
- D-3 customer identity key, D-4 built-in GL vs external accounting, D-5 e-commerce build-vs-buy:
  deferred to Phase 5/6 — tables are structure only, no decision baked in.
- AI never posts directly; approval creates a follow-on document only.
- Reversal, never edit, for posted documents.
