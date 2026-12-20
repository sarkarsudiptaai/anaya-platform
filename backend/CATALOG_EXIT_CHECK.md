# Catalog — Exit Check v2 (prove the aligned service end-to-end)

Rewritten 2026-12-04 for Catalog v2 (blueprint-v2 alignment, built 2026-12-04):
CQRS with MediatR, FluentValidation, repositories + unit of work, 7 controllers,
JWT auth with `catalog.read` / `catalog.write` permissions. Port 5002.
**This replaces the v1 check (2026-11-18). Do not run the v1 check against v2
code — its test counts and unauthenticated API calls do not survive v2.**

Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here. Verified here instead:
all 7 projects (Catalog Domain/Application/Infrastructure/Api/Tests, Identity
Api/Tests) build 0 warnings 0 errors; Catalog Api smoke-tested live
(/health 200, /health/ready 503 without a DB, Swagger 200, anonymous calls 401).

## What "pass" means

1. `02_catalog.sql` applied: 11 tables in `anaya_catalog`, including
   `outbox_events` and `inbox_events`.
2. `dotnet test`: 164 unit tests pass, 12 database tests pass (not skipped).
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One SKU created through the API with a valid platform JWT, visible in the
   database, with its `CatalogSkuCreated` outbox row `PUBLISHED` (RabbitMQ up)
   — or `PENDING` with the relay retrying (RabbitMQ down; the API must not
   crash) — **and the outbox row's aggregate id equals the SKU's id** (the v2
   fix: v1 wrote `Guid.Empty` for Sku/Category/UoM creates).
5. Consumer inbox: **not provable yet** — no consumer service exists. What this
   check proves is API → database → outbox → RabbitMQ exchange (`anaya.events`).
   The consumer-inbox leg is proven when Pricing (5003) is built. Do not treat
   a PUBLISHED outbox row as proof a consumer got it — it only proves the relay
   handed the event to the exchange.

## Auth — read this before the API steps

v2 enforces auth on every API route except `/health` and `/health/ready`.
Unauthenticated calls return **401**; a token without the needed permission
returns **403**. You need a platform JWT from Identity (green on your machine
since 2026-12-04):

1. Log in through Keycloak as the Identity admin user (see `KEYCLOAK_SETUP.md`
   Step 7), then `POST http://localhost:5001/api/auth/login` with the
   authorization code or ID token. Copy the `accessToken` from the response.
   The admin user has the OWNER role, which carries `catalog.read` and
   `catalog.write`.
2. In Swagger (http://localhost:5002/swagger) click **Authorize** and paste
   `Bearer <accessToken>`. Every call below then carries the token. With
   `curl`, add `-H "Authorization: Bearer <accessToken>"`.
3. Identity and Catalog must validate tokens with the **same signing key**.
   In local dev both APIs use the same DEV ONLY placeholder from their
   `appsettings.Development.json`, so this already works. In any other
   environment, set the same `Jwt:SigningKey` on both.

## Order matters — UoM and category first

`catalog.skus.base_uom_id` is NOT NULL, and a SKU needs an existing category
and an existing UoM. Create in this order: UoM → category → SKU. If you
create the SKU first you will get a 400 validation error, not a bug.

## Path A — Docker (recommended, ~10 minutes)

Schema file is bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. It is a verbatim copy of
`anaya-backend-framework/sql/02_catalog.sql`.

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres rabbitmq redis
psql -h localhost -U anaya -d anaya_catalog -f sql/02_catalog.sql
# Expect: 11 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build catalog-api
curl http://localhost:5002/health/ready   # expect 200 once Postgres answers
```

## Path B — Local Postgres, no Docker

```bash
createdb anaya_catalog
psql -d anaya_catalog -f sql/02_catalog.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Catalog="Host=localhost;Database=anaya_catalog;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Catalog="Host=localhost;Database=anaya_catalog;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Catalog/Anaya.Catalog.Api
# In a second terminal: curl http://localhost:5002/health/ready  # expect 200
```

RabbitMQ and Redis are optional on this path: with no broker the relay
retries forever without crashing the API, and with no Redis string the SKU
cache falls back to in-memory. The outbox row will stay `PENDING` until a
broker is up — that is expected, not a failure.

## Step 1 — Tests (proves handlers, validators, domain + outbox write)

```bash
cd tests/Anaya.Catalog.Tests
# Bash:
export CATALOG_TEST_CONNECTION="Host=localhost;Database=anaya_catalog;Username=<you>;Password=<yours>"
# PowerShell: $env:CATALOG_TEST_CONNECTION="Host=localhost;Database=anaya_catalog;Username=<you>;Password=<yours>"
dotnet test
```

Expect: **164 unit tests pass; the 12 database tests pass** (they skip, not
fail, if the connection string is missing — a skip here means the string was
not picked up, so re-check the export). The database tests create a SKU and
assert exactly one `CatalogSkuCreated` outbox row **with the SKU's id**,
duplicate SKU code → conflict, and deactivate → a `CatalogSkuUpdated` row.

## Step 2 — Create one SKU through the API

Get a token first (see Auth above), then Swagger: http://localhost:5002/swagger
— POST in this order, copying the `id` out of each response:

1. `POST /api/uoms`
   `{"code":"PCS","name":"Piece","isBase":true,"baseUomId":null,"conversionFactor":null}`
2. `POST /api/categories`
   `{"code":"PERSONAL-CARE","name":"Personal Care","parentId":null}`
3. `POST /api/skus` (use the two ids above)
   `{"skuCode":"SKU-TEST-001","name":"Colgate Toothpaste 100g","categoryId":"<category-id>","brandId":null,"baseUomId":"<uom-id>","makeOrBuy":"BUY","hsnCode":null,"barcode":null}`

Expect 201 each time. `makeOrBuy` must be `MAKE` or `BUY` (uppercase).
Then `GET /api/skus/<sku-id>` should return the SKU, and a second
`GET /api/skus?search=Colgate` should list it (this also exercises the cache).
Try one call without the token to confirm the 401: `GET /api/categories`
with no `Authorization` header must return 401, not data.

Deletes now return **204 NoContent** on success (v1 returned 200). A guarded
delete of an in-use Brand, Category or UoM returns **409**.

## Step 3 — Verify in the database (the proof)

```sql
-- the SKU landed
SELECT id, sku_code, name, make_or_buy, is_active FROM catalog.skus
 WHERE sku_code = 'SKU-TEST-001';
-- the outbox event was written in the same transaction, then published,
-- WITH THE SKU'S REAL ID (v1 wrote Guid.Empty here — that is the bug v2 fixes)
SELECT event_type, aggregate_id, status, published_at FROM catalog.outbox_events
 ORDER BY occurred_at DESC LIMIT 5;
```

Expect: one `CatalogSkuCreated` row whose `aggregate_id` equals the SKU's `id`
from the first query. `status = PUBLISHED` within ~5 seconds if RabbitMQ is up
(the relay polls every 5s); `PENDING` if no broker is running — start the
broker (Path A) and watch it flip to `PUBLISHED`. Optionally check RabbitMQ
management at http://localhost:15672 for the `anaya.events` exchange. No queue
is bound to it yet, so an unrouted message there is expected — there is no
consumer to receive it.

## Slice 4 — barcode lookup (S-E2.13)

Prerequisite: PLU block at the end of `sql/02_catalog.sql`
(`plu_code` + partial unique indexes on barcode/PLU).

1. Create >100 SKUs, give the last a barcode + PLU → `GET
   /catalog/api/skus/lookup?code=<barcode>` resolves it (exact indexed
   lookup, not a paged scan); `?code=<plu>` resolves with matchKind PLU.
2. Duplicate barcode or PLU on a second SKU → 409.
3. Weighed barcode: prefix 21 + 5-digit PLU + grams + EAN-13 check digit
   → matchKind EMBEDDED, quantity in kg. Prefix 22 + paise → embeddedPrice.
   Bad check digit → not embedded (falls through to not-found).
4. Unknown code → 404 with the manager-flow message (manager creates/links
   the SKU with catalog.write; cashier never invents a price).

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- If a call returns 401, say which call and whether the token came from the
  Identity login in the Auth section above — do not edit the code to work
  around auth first.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

Catalog v2 is proven and the template is the blueprint-v2 reference for the
next service. Next in the agreed order: **Pricing (5003)** — the first real
consumer of `CatalogSkuCreated`. Its build is still blocked on your call:
apply the 6 verified edits, remove Pricing from the solution until its turn,
or leave it untouched (it currently fails `dotnet build Anaya.sln` with 1
error, CS0234 — build Catalog/Identity projects directly until then).

## Slice 7 addendum — barcode register + GS1 (2026-12-19)

Run the appended Slice 7 block in `sql/02_catalog.sql` once on existing
DBs (`sku_barcodes`, partial unique active barcode per tenant).
Verify: add a PACK barcode (multiplier 12) to a SKU
(`POST /api/skus/{id}/barcodes`, catalog.write), scan it via
`GET /api/skus/lookup?code=...` → `matchKind=REGISTER`,
`qtyMultiplier=12`; the same barcode on a second SKU → 409; a GS1
string `(01)0890...(10)LOT42(17)270131` → `matchKind=GS1` with lot +
expiry for batch capture. Deactivated barcodes stop resolving.

## Slice 11 addendum — attributes/tax/UoM/variants (2026-12-20)

Run `sql/02_catalog.sql` Slice 11 block once. Verify: attribute
definition (ENUM) + value validation + required-missing + search by
value; tenant HSN override beats global rate inside its effective
window only, unknown HSN fails closed; tax preview matches POS totals
for inclusive 18% intra/inter-state; rate-change impact preview counts
affected SKUs; UoM policy fractional refusal + case→each conversion;
variant matrix generates child SKUs once (regeneration skips existing);
kit explosion + cycle refusal; discontinued SKU unsellable but
returnable. Partial: barcode assignment, parent roll-up, transaction
UoM conversion, search index feed, idempotent creates.
