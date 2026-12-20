# Pricing — Exit Check (prove the service end-to-end)

Written 2026-12-04 for Pricing (5003), repaired and verified the same day:
the 6 edits that unblocked its build, plus one CS0108 rename. Pricing is the
first real consumer of `CatalogSkuCreated`. Port 5003.

Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here. Verified here instead:
all 5 Pricing projects build 0 code warnings 0 errors (the whole solution
builds too), and the Api smoke-tested live (/health 200, /health/ready 503
without a DB, Swagger 200, anonymous calls 401).

## What "pass" means

1. `03_pricing.sql` applied: 9 tables in `anaya_pricing`, including
   `outbox_events` and `inbox_events`.
2. `dotnet test`: 20 unit tests pass, 3 database tests pass (not skipped).
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One price set through the API and visible in the database, with its
   `PricingPriceChanged` outbox row `PUBLISHED` (RabbitMQ up) — or `PENDING`
   with the relay retrying (RabbitMQ down; the API must not crash).
5. Consumer leg (the reason Pricing exists): a SKU created in Catalog AFTER
   Pricing is running appears once in Pricing's `inbox_events` as
   `CatalogSkuCreated` with status `PROCESSED`. A re-delivered event must NOT
   create a second row.

## Auth — read this before the API steps

Pricing enforces auth on every API route except `/health` and `/health/ready`.
Unauthenticated calls return **401**; a token without the needed permission
returns **403**. You need a platform JWT from Identity (green on your machine
since 2026-12-04): log in through Keycloak as the Identity admin user (see
`KEYCLOAK_SETUP.md` Step 7), then `POST http://localhost:5001/api/auth/login`
with the authorization code or ID token, and copy the `accessToken`. The admin
user has the OWNER role, which carries `pricing.read` and `pricing.write`.
In Swagger (http://localhost:5003/swagger) click **Authorize** and paste
`Bearer <accessToken>`. Identity and Pricing must validate tokens with the
**same signing key** — in local dev both use the same DEV ONLY placeholder from
their `appsettings.Development.json`, so this already works.

## Order matters — price list first, then a price

A price lives in a price list, and the effective-price lookup needs an ACTIVE
list covering the store (or the ACTIVE central list). Create the list, activate
it, then set the price. Use the SKU id from the Catalog v2 exit check
(SKU-TEST-001, "Colgate Toothpaste 100g") so the two checks chain together.

## Path A — Docker (recommended, ~10 minutes)

Schema file is bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. It is a verbatim copy of
`anaya-backend-framework/sql/03_pricing.sql`.

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres rabbitmq redis
psql -h localhost -U anaya -d anaya_pricing -f sql/03_pricing.sql
# Expect: 9 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build pricing-api
curl http://localhost:5003/health/ready   # expect 200 once Postgres answers
```

Note: the compose file has no `pricing-api` service yet (it was written when
only Catalog and Identity existed). Until one is added, run Pricing from the
host with Path B while Postgres/RabbitMQ/Redis run in Docker.

## Path B — Local Postgres, no Docker

```bash
createdb anaya_pricing
psql -d anaya_pricing -f sql/03_pricing.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Pricing="Host=localhost;Database=anaya_pricing;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Pricing="Host=localhost;Database=anaya_pricing;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Pricing/Anaya.Pricing.Api
# In a second terminal: curl http://localhost:5003/health/ready  # expect 200
```

RabbitMQ and Redis are optional on this path: with no broker the relay
retries forever without crashing the API. The outbox row will stay `PENDING`
until a broker is up — that is expected, not a failure. The consumer worker
also needs the broker: without it, no `CatalogSkuCreated` ever reaches the
inbox, so Step 4 below can only pass on Path A (or Path B with a broker up).

## Step 1 — Tests (proves handlers, domain + outbox/inbox writes)

```bash
cd tests/Anaya.Pricing.Tests
# Bash:
export PRICING_TEST_CONNECTION="Host=localhost;Database=anaya_pricing;Username=<you>;Password=<yours>"
# PowerShell: $env:PRICING_TEST_CONNECTION="Host=localhost;Database=anaya_pricing;Username=<you>;Password=<yours>"
dotnet test
```

Expect: **20 unit tests pass; the 3 database tests pass** (they skip, not
fail, if the connection string is missing — a skip here means the string was
not picked up, so re-check the export). The database tests prove SetPrice
writes a `PricingPriceChanged` outbox row, GetEffectivePrice returns the set
price through the real repositories, and a `CatalogSkuCreated` is recorded
exactly once in the inbox.

Honest gap: this test project has **no Api (HTTP) tests and no validator
tests** — unlike Catalog v2. The live Swagger steps below are the Api proof
until those are backfilled.

## Step 2 — Set one price through the API

Get a token first (see Auth above), then Swagger: http://localhost:5003/swagger
— POST in this order:

1. `POST /api/PriceLists`
   `{"code":"CENTRAL","name":"Central","scope":"CENTRAL","storeId":null,"currency":"INR","effectiveFrom":null,"effectiveTo":null}`
   Expect 201; copy the list `id`.
2. `POST /api/PriceLists/{id}/activate` — expect 200, status ACTIVE.
3. `POST /api/Prices/set` (the price list id goes in the body; use the SKU id
   from the Catalog check)
   `{"priceListId":"<list-id>","skuId":"<sku-id>","mrp":330,"sellingPrice":300,"validFrom":"2026-12-04","validTo":null,"reason":"Launch price"}`
   Expect 201.
4. `GET /api/Prices/effective?skuId=<sku-id>` — expect 200 with
   `sellingPrice` 300, `discountAmount` 0, `finalPrice` 300 (no promotion yet).
   Try one call without the token to confirm the 401: `GET /api/PriceLists`
   with no `Authorization` header must return 401, not data.

Optional — the approval flow (R4 A06): `POST /api/PriceChangeRequests`
with `{"skuId":"<sku-id>","newPrice":280,"reason":"Margin test","marginCheckPassed":true}`,
then approve it and apply it to the list. A request whose margin check came
back false must NOT approve (expect 400).

## Step 3 — Verify in the database (the proof)

```sql
-- the price landed
SELECT price_list_id, sku_id, mrp, selling_price FROM pricing.price_list_items
 WHERE sku_id = '<sku-id>';
-- the outbox event was written in the same transaction, then published
SELECT event_type, aggregate_id, status, published_at FROM pricing.outbox_events
 ORDER BY occurred_at DESC LIMIT 5;
```

Expect: one `PricingPriceChanged` row. `status = PUBLISHED` within ~5 seconds
if RabbitMQ is up (the relay polls every 5s); `PENDING` if no broker is
running.

## Step 4 — Verify the consumer leg (Catalog → Pricing)

With RabbitMQ up and Pricing running, create a NEW SKU in Catalog (any code,
e.g. SKU-TEST-002 — do not reuse SKU-TEST-001, its event already fired). Then:

```sql
SELECT event_id, status FROM pricing.inbox_events ORDER BY received_at DESC LIMIT 5;
```

Expect: one row for the new SKU's `CatalogSkuCreated`, status `PROCESSED`.
There is no replay: an event fired while Pricing was down is gone, so if the
row is missing, create another SKU and watch again. If the row appears twice,
the idempotency is broken — report it, do not work around it.

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- If a call returns 401, say which call and whether the token came from the
  Identity login in the Auth section above — do not edit the code to work
  around auth first.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

Pricing is proven, including the first real consumer leg. Next in the agreed
order: **Procurement (5004)** — PO → GRN → supplier invoice, the first service
that writes stock-affecting documents. The Catalog v2 exit check and this
check can both be run from the same machine session: Identity on 5001,
Catalog on 5002, Pricing on 5003.

## Slice 11 addendum — pricing rules engine (2026-12-20)

Run `sql/03_pricing.sql` Slice 11 block once. Verify: create/activate
stackable percent rules and quote a basket (second discount on
remaining net, explain lists both); exclusive rule stops stacking;
exclusivity group picks first only; BOGO free unit at cheapest eligible
price; bundle needs every SKU; coupon rule without code is rejected
with reason, with code stacks; promotion created with rule fields
publishes them in the master pack. Partial: POS does not call quote
online; bundle value percent-vs-amount rule per BUILD_NOTES.
