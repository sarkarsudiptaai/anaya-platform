# Anaya Platform — Backend Framework & SQL Schema

Microservices from the start, per the planning file. One PostgreSQL 16 database per service,
one API gateway, RabbitMQ for events, Redis as the single central cache, MongoDB for reporting data.

## What is in this folder

| File | Contents |
|---|---|
| `CONVENTIONS.md` | Service inventory, naming/type rules, outbox pattern, how to run |
| `README.md` | This file — structure, solution tree, events, verification |
| `sql/01_identity.sql` … `sql/16_integration.sql` | DDL, one file per service database |

## Services, databases, ports, tables

| # | Service | Database | Schema | Port | Tables |
|---|---------|----------|--------|------|--------|
| 1 | identity | anaya_identity | identity | 5001 | 14 |
| 2 | catalog | anaya_catalog | catalog | 5002 | 11 |
| 3 | pricing | anaya_pricing | pricing | 5003 | 9 |
| 4 | procurement | anaya_procurement | procurement | 5004 | 10 |
| 5 | production | anaya_production | production | 5005 | 14 |
| 6 | inventory | anaya_inventory | inventory | 5006 | 11 |
| 7 | warehouse | anaya_warehouse | warehouse | 5007 | 10 |
| 8 | pos | anaya_pos | pos | 5008 | 9 |
| 9 | orders | anaya_orders | orders | 5009 | 10 |
| 10 | returns | anaya_returns | returns | 5010 | 7 |
| 11 | customer | anaya_customer | customer | 5011 | 7 |
| 12 | finance | anaya_finance | finance | 5012 | 11 |
| 13 | gst | anaya_gst | gst | 5013 | 8 |
| 14 | planning | anaya_planning | planning | 5014 | 8 |
| 15 | exceptions | anaya_exceptions | exceptions | 5015 | 8 |
| 16 | reporting | MongoDB (no SQL) | — | 5016 | — |
| 17 | integration | anaya_integration | integration | 5017 | 8 |

**Total: 157 tables across 17 SQL files** (01–16 plus 01b identity auth; identity is 16 tables incl. 01b). API Gateway on port 5000.
Every service database also carries `outbox_events` and `inbox_events`
(16 + 16 = 32 of the 157 tables) — the transactional outbox/inbox pattern, so no
service ever calls another service's database and no distributed transaction is needed.

## .NET solution tree

```
Anaya.sln
src/
  ApiGateway/                        # YARP reverse proxy, port 5000, JWT validation
  Shared/
    Anaya.Shared.Kernel/             # Result type, errors, outbox publisher, idempotency guard
    Anaya.Shared.Contracts/          # Event contracts (records, one per event below)
  Services/
    Identity/Anaya.Identity.Api/     # + .Application / .Domain / .Infrastructure
    Catalog/Anaya.Catalog.Api/       #   (same four-project layout per service)
    Pricing/Anaya.Pricing.Api/
    Procurement/Anaya.Procurement.Api/
    Production/Anaya.Production.Api/
    Inventory/Anaya.Inventory.Api/
    Warehouse/Anaya.Warehouse.Api/
    Pos/Anaya.Pos.Api/
    Orders/Anaya.Orders.Api/
    Returns/Anaya.Returns.Api/
    Customer/Anaya.Customer.Api/
    Finance/Anaya.Finance.Api/
    Gst/Anaya.Gst.Api/
    Planning/Anaya.Planning.Api/
    Exceptions/Anaya.Exceptions.Api/
    Reporting/Anaya.Reporting.Api/   # reads MongoDB only
    Integration/Anaya.Integration.Api/
  Workers/
    OutboxRelay.Worker/              # outbox_events -> RabbitMQ, per service
    ReportingSync.Worker/            # projects Postgres events -> MongoDB collections
tests/
  <Service>.Tests/                   # unit + integration tests per service (TDD, Step 5)
docker/
  docker-compose.yml                 # 16x postgres, rabbitmq, redis, mongodb, gateway
  Dockerfile.template                # one template, all services build from it
k8s/
  helm/anaya/                        # per-service Deployment / Service / HPA
```

Service template (each service): `Program.cs` (minimal API + auth + health checks),
`appsettings.json` (connection string to its own DB only), `Dockerfile`, outbox publisher
wired in, no reference to any other service's project or database.

## How services talk

- **Synchronous (only where the user waits):** price, tax, availability (ATP), payment authorisation —
  via the gateway to the owning service's HTTP API.
- **Everything else: events via RabbitMQ**, published from `outbox_events` by the relay worker,
  consumed idempotently via `inbox_events`. Key events:
  `UserCreated`, `SkuCreated`, `PriceChanged`, `PriceChangeApproved`,
  `PurchaseOrderCreated`, `GoodsReceived`, `WorkOrderReleased`, `ProductionReceived`,
  `StockMoved`, `StockReserved`, `TransferCreated`, `SaleCompleted`, `DayClosed`,
  `OrderConfirmed`, `OrderFulfilled`, `ReturnReceived`, `RefundProcessed`,
  `LoyaltyPointsEarned`, `JournalPosted`, `EInvoiceGenerated`, `ForecastEvaluated`,
  `AnomalyDetected`, `AiRecommendationApproved`, `WebhookDelivered`.
- **Cross-service references are plain uuid columns, never foreign keys** — a service owns
  its own data; anything it needs from another service arrives as an event or a read API call.
- **Offline POS:** sales created offline carry `idempotency_key`; on sync they go through
  `offline_sync_queue` into the POS service, then to Inventory (ledger first), Finance, Reporting.
  Conflicts land in `sync_conflicts` for a human to resolve — server wins for masters,
  a charged price never silently changes.

## Reporting (MongoDB, no SQL)

Collections projected from Postgres events by `ReportingSync.Worker`:
`sales_daily`, `stock_snapshots`, `kpi_values`, `report_runs`, `forecast_accuracy`,
`customer_360`, `anomaly_summary`. Reporting never queries the transactional databases.

## How to run the schema

```bash
# PostgreSQL 13+ (gen_random_uuid() is built-in from 13; on 12 enable pgcrypto)
createdb anaya_identity
psql -d anaya_identity -f sql/01_identity.sql
# repeat per service: createdb anaya_<service> && psql -d anaya_<service> -f sql/<nn>_<service>.sql
```

DDL only — no seed data. Run each file against its own database; files are independent
and can be applied in any order (no cross-database dependencies by design).

## Rules carried into the schema

- Gate G1: weighted-average valuation (`production_costs.costing_basis`), negative stock disallowed
  (ATP floors availability at zero; `stock_balances.available_qty` is a generated column).
- Inventory ledger carries quantities only, never money. Finance journal carries money only, no stock.
- Reversal, never edit, for posted documents (`journal_entries` status REVERSED, not edited).
- AI never posts directly: `ai_recommendations` need a row in `ai_approvals`; approval creates a
  follow-on document only.
- Forecast accuracy is WAPE + Bias (K47), recorded on `forecast_evaluations`.

## Verification performed (2026-11-17)

- All 16 files parsed with the real PostgreSQL parser (pglast): **705 statements, 0 parse errors**.
- **155 tables** counted from the files at the time (157 with 01b, added later); no duplicate business table names
  (only `outbox_events`/`inbox_events` repeat, once per service, by design).
- Every foreign key checked: all targets are defined in the same file — no cross-service FKs.
- Zero `INSERT` statements. Every table has a `COMMENT ON TABLE`.
- `inventory_ledger` verified to contain no money column.
- **Not verified:** execution against a live PostgreSQL instance (none available here).
  Babi runs the files against his own databases and reports any error back.

## Open items — read before building on this

- `skus.base_uom_id` is NOT NULL while RQ-08 (UoM per SKU) is still unconfirmed. If UoM values
  are not ready, make it nullable or fill it when M01 is signed — your call.
- `-- TO CONFIRM:` markers in the files: UoM values, variant SKUs (RQ-06, structure only),
  subcontractor (17.8, structure only), HSN codes, Supplier 2/3 names, loyalty customer names,
  B2B credit limits and payment terms, reason-code sets. Nothing invented.
- `finance.gl_accounts` is structure only — D-4 (built-in GL vs external accounting) is deferred
  to Phase 6 entry. `customer.customers` is structure only — customer master freezes in Phase 5 (D-3).
- Ginesys: Unknown — to verify, on every file header. No vendor functionality assumed.
