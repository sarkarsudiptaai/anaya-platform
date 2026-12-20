# Procurement — Exit Check (prove the service end-to-end)

Written 2026-12-04 for Procurement (5004), built the same day to the
blueprint-v2 pattern: PO → GRN → supplier invoice with 3-way match. Port 5004.

Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here. Verified here instead:
all 5 Procurement projects build 0 warnings 0 errors (the whole solution
builds too), and the Api smoke-tested live (/health 200, /health/ready 503
without a DB, Swagger 200, anonymous calls 401, 27 API paths).

## What "pass" means

1. `04_procurement.sql` applied: 10 tables in `anaya_procurement`, including
   `outbox_events` and `inbox_events`.
2. `dotnet test`: 275 unit tests pass, 12 database tests pass (not skipped).
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One PO created, approved, submitted, received (GRN posted) and invoiced
   through the API, with the 3-way match coming back MATCHED — and the
   `ProcurementGoodsReceived` outbox row `PUBLISHED` (RabbitMQ up) or `PENDING`
   with the relay retrying (RabbitMQ down; the API must not crash).
5. Consumer leg: **not provable yet** — `ProcurementGoodsReceived` carries the
   received lines so Inventory (5006) can post stock without a follow-up read,
   but Inventory is not built. What this check proves is API → database →
   outbox → RabbitMQ exchange (`anaya.events`). Do not treat a PUBLISHED
   outbox row as proof a consumer got it.

## Auth — read this before the API steps

Procurement enforces auth on every API route except `/health` and
`/health/ready`. Unauthenticated calls return **401**; a token without the
needed permission returns **403**. You need a platform JWT from Identity
(green on your machine since 2026-12-04): log in through Keycloak as the
Identity admin user (see `KEYCLOAK_SETUP.md` Step 7), then
`POST http://localhost:5001/api/auth/login` with the authorization code or ID
token, and copy the `accessToken`. The admin user has the OWNER role, which
carries `procurement.read` and `procurement.write`. In Swagger
(http://localhost:5004/swagger) click **Authorize** and paste
`Bearer <accessToken>`. Identity and Procurement must validate tokens with the
**same signing key** — in local dev both use the same DEV ONLY placeholder from
their `appsettings.Development.json`, so this already works.

## Rules the flow depends on (read before running it)

- **PO lifecycle is approve-then-submit.** Approve (DRAFT only) records who
  approved and stays DRAFT; Submit requires an approval and moves DRAFT → SENT.
  Approval is a recorded decision, not a status — there is no APPROVED value in
  the status list. The approver id comes from the JWT, never from the body.
- **Over-receipt is disallowed.** Received qty can never exceed ordered qty;
  there is no tolerance policy in v1 — over-receipt fails the whole post and
  nothing is saved.
- **3-way match rule:** expected = Σ accepted qty × PO unit cost over the
  posted GRN's lines; variance = invoice amount − expected; zero → MATCHED,
  anything else → MISMATCH. A mismatched invoice can only be approved after a
  person resolves the mismatch; resolution never rewrites the variance.
- **Document numbers are client-supplied** (PO-2001 shape, per the M01
  document-numbering series) — there is no server-side sequence. Uniqueness is
  checked in handlers. **Idempotency:** a PO or GRN create with a repeated
  `IdempotencyKey` returns the original document instead of creating a second.
- **Cross-service ids are NOT validated** (StoreId, SkuId, UomId): no
  in-process way to check them. Use the store from Identity and the SKU id
  from the Catalog check (SKU-TEST-001) so the chain stays real. Supplier
  existence IS validated (same service).
- Wrong-state transitions return **400**; uniqueness / in-use guards return
  **409**. Only Supplier has a delete, guarded (a PO exists → 409). POs, GRNs,
  invoices and returns are cancelled / rejected / completed, never deleted.

## Path A — Docker (recommended, ~10 minutes)

Schema file is bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. It is a verbatim copy of
`anaya-backend-framework/sql/04_procurement.sql`.

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres rabbitmq redis
psql -h localhost -U anaya -d anaya_procurement -f sql/04_procurement.sql
# Expect: 10 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build procurement-api
curl http://localhost:5004/health/ready   # expect 200 once Postgres answers
```

## Path B — Local Postgres, no Docker

```bash
createdb anaya_procurement
psql -d anaya_procurement -f sql/04_procurement.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Procurement="Host=localhost;Database=anaya_procurement;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Procurement="Host=localhost;Database=anaya_procurement;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Procurement/Anaya.Procurement.Api
# In a second terminal: curl http://localhost:5004/health/ready  # expect 200
```

RabbitMQ is optional on this path: with no broker the relay retries forever
without crashing the API. The outbox row will stay `PENDING` until a broker is
up — that is expected, not a failure.

## Step 1 — Tests (proves handlers, validators, domain + outbox writes)

```bash
cd tests/Anaya.Procurement.Tests
# Bash:
export PROCUREMENT_TEST_CONNECTION="Host=localhost;Database=anaya_procurement;Username=<you>;Password=<yours>"
# PowerShell: $env:PROCUREMENT_TEST_CONNECTION="Host=localhost;Database=anaya_procurement;Username=<you>;Password=<yours>"
dotnet test
```

Expect: **275 unit tests pass; the 12 database tests pass** (they skip, not
fail, if the connection string is missing — a skip here means the string was
not picked up, so re-check the export). The database tests prove PO create →
outbox row with the real id, duplicate PO number → Conflict, GRN post flowing
quantities (order → RECEIVED), and invoice 3-way match → MATCHED variance 0.

## Step 2 — Run one PO end-to-end through the API

Get a token first (see Auth above), then Swagger: http://localhost:5004/swagger
— POST in this order, copying the `id` out of each response. Use the store id
from Identity and the SKU id from the Catalog check.

1. `POST /api/suppliers`
   `{"code":"SUP-001","name":"Anaya Wholesale","gstin":null,"contactJson":null,"paymentTerms":"NET30"}`
   Expect 201; copy the supplier `id`.
2. `POST /api/purchase-orders`
   `{"poNumber":"PO-2001","supplierId":"<supplier-id>","storeId":"<store-id>","orderDate":"2026-12-04","expectedDate":"2026-12-11","idempotencyKey":"PO-2001-1","lines":[{"skuId":"<sku-id>","uomId":null,"qtyOrdered":10,"unitCost":99}]}`
   Expect 201; copy the PO `id` and the first line's `id`.
3. `POST /api/purchase-orders/{id}/approve` (empty body) — expect 200.
   Then `POST /api/purchase-orders/{id}/submit` (empty body) — expect 200,
   status SENT. Approving again now must fail 400 (wrong state).
4. `POST /api/goods-receipts`
   `{"grnNumber":"GRN-1001","poId":"<po-id>","storeId":"<store-id>","receivedDate":"2026-12-04","idempotencyKey":"GRN-1001-1","lines":[{"poLineId":"<po-line-id>","skuId":"<sku-id>","qtyReceived":10,"qtyAccepted":10,"batchId":null}]}`
   Expect 201; copy the GRN `id` and line `id`.
5. `POST /api/goods-receipts/{id}/submit-for-qc` (empty body) — expect 200.
   Then `POST /api/goods-receipts/{id}/lines/{lineId}/qc` with
   `{"passed":true}` — expect 200.
   Then `POST /api/goods-receipts/{id}/post` (empty body) — expect 200.
   The PO should now read RECEIVED.
6. `POST /api/supplier-invoices`
   `{"invoiceNumber":"INV-SUP-001","supplierId":"<supplier-id>","poId":"<po-id>","invoiceDate":"2026-12-04","amount":990,"taxAmount":0}`
   Expect 201; copy the invoice `id`. (Amount = 10 × ₹99. Tax is 0 here so the
   match maths is exact; GST belongs to the GST service, not this check.)
7. `POST /api/supplier-invoices/{id}/match` with `{"grnId":"<grn-id>"}`
   — expect 201, a three-way-match resource with status MATCHED and variance 0.
8. `GET /api/purchase-orders/{id}` — expect status RECEIVED with the line
   showing 10 received. Try one call without the token to confirm the 401:
   `GET /api/suppliers` with no `Authorization` header must return 401.

Try the guards once: receive 11 against the 10 ordered (expect 400, nothing
saved), and delete the supplier (expect 409 — the PO exists).

## Step 2b — Supplier return, cumulative cap, stock-out leg L11 (built 2026-12-19)

`supplier_returns.store_id` is copied from the GRN at create (integration
pass §8 L11) and carried on `ProcurementSupplierReturnCompleted` so
Inventory posts the returned goods out of the GRN's store. On a
procurement database created before 2026-12-19, backfill it first (fresh
installs from `sql/04_procurement.sql` already have the column) — run
this **before** starting the new Procurement build, or EF reads of
legacy rows fail:

```sql
ALTER TABLE procurement.supplier_returns
  ADD COLUMN IF NOT EXISTS store_id uuid;
UPDATE procurement.supplier_returns sr
   SET store_id = gr.store_id
  FROM procurement.goods_receipts gr
 WHERE gr.id = sr.grn_id AND sr.store_id IS NULL;
ALTER TABLE procurement.supplier_returns
  ALTER COLUMN store_id SET NOT NULL;
```

Also drain or discard pre-2026-12-19 `ProcurementSupplierReturnCompleted`
outbox rows: they carry no StoreId, so Inventory's L11 leg fails and
requeues on them (INVENTORY_EXIT_CHECK §2h).

Against the posted GRN from Step 2 (10 accepted at `<store-id>`):

1. `POST /api/supplier-returns`
   `{"grnId":"<grn-id>","skuId":"<sku-id>","qty":4,"reasonCode":"DAMAGED"}`
   Expect 201, status DRAFT, and `storeId` in the response equal to the
   GRN's store — copied, not supplied by the caller. Copy the return `id`.
2. `POST /api/supplier-returns/{id}/approve` → 200 APPROVED.
   `POST /api/supplier-returns/{id}/complete` → 200 COMPLETED. The outbox
   payload for `ProcurementSupplierReturnCompleted` must carry `storeId`,
   `skuId` and `qty` 4; with Inventory + RabbitMQ up, Store stock drops
   by 4 (INVENTORY_EXIT_CHECK §2h step 1).
3. **Cumulative cap.** Create a second return of 7 against the same GRN:
   expect **400** — 4 already committed (approved/completed) + 7 exceeds
   the 10 accepted. Create one of 6 instead → 201; approve it → 200
   (4 + 6 = 10 exactly). Create two further drafts of 10 each against a
   fresh GRN: both creates succeed (DRAFTs do not count — there is no
   draft cancel/delete, so an abandoned draft must not block a correct
   return), the first approve succeeds, the second approve must return
   **400**. That is the cap biting at the committing transition.

## Step 3 — Verify in the database (the proof)

```sql
-- the PO, GRN and match landed
SELECT po_number, status FROM procurement.purchase_orders WHERE po_number = 'PO-2001';
SELECT grn_number, status FROM procurement.goods_receipts WHERE grn_number = 'GRN-1001';
SELECT status, variance_amount FROM procurement.three_way_matches
 WHERE invoice_id = '<invoice-id>';
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM procurement.outbox_events
 ORDER BY occurred_at DESC LIMIT 8;
```

Expect: `ProcurementPurchaseOrderCreated`, `ProcurementPurchaseOrderApproved`,
`ProcurementGoodsReceived` and `ProcurementInvoiceMatched` rows, each with the
real aggregate id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is up
(the relay polls every 5s); `PENDING` if no broker is running.

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- If a call returns 401, say which call and whether the token came from the
  Identity login in the Auth section above — do not edit the code to work
  around auth first.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

Procurement is proven: the first service that writes stock-affecting documents,
and the producer of the `ProcurementGoodsReceived` event Inventory will consume.
Next in the agreed order: **Production (5005)** — BOM, work orders, QC,
subcontracting, production costing. The four exit checks run from the same
machine session: Identity on 5001, Catalog on 5002, Pricing on 5003,
Procurement on 5004.

## Slice 7 addendum — scan-to-receive draft (2026-12-19)

Consumer queue `procurement.pos-offline-document`: an offline
RECEIVE_DRAFT (reference = PO id) becomes a DRAFT GRN
(`GRN-HH-...`) — QC and posting stay human, stock moves only on GRN
post. Over-receipt (already received + scanned > ordered) fails the
document and creates nothing; the same guard now runs at GRN create.
Verify redelivery creates no second GRN (inbox + idempotency key).
