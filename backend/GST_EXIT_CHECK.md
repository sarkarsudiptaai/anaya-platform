# GST (5013) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves GST end to end: filings, e-invoices, e-way bills, the GST ledger,
ITC claims and reconciliations.

No slab rates, no HSN codes and no portal calls exist in this service —
the DDL carries no rate table, no HSN-rate mapping and no place-of-supply
rule (the sql/13 header says the slab rates and HSN codes come from the
master-data freeze and nothing is seeded), so none was invented. E-invoice
and e-way bill generation against government portals stays placeholder-only
per the standing decision: this service records the documents and their
statuses; it does not call any live portal. GST consumes nothing — the tax
legs arrive through this API. The likely consumers (PosSaleCompleted /
OrderConfirmed → ledger entry, Finance JournalEntryPosted → reconciliation
input) need the tax-computation rules, so they wait for the M01 GST
rates/HSN freeze.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_gst`
  - `psql -d anaya_gst -f sql/13_gst.sql` (8 tables, schema `gst`)
- `sql/13_gst.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `gst.read` / `gst.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start GST: `docker compose up -d gst-api` (port 5013), or run
  the Api from the project folder:
  `dotnet run --project src/Services/GST/Anaya.GST.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5013).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **20 `/api` paths,
  29 operations** across 6 controllers.
- Anonymous `GET /api/gst-filings`, `/api/e-invoices` → 401 (the
  fallback authenticated-user policy). A token with only `gst.read`
  calling `POST /api/gst-filings` → 403.

## 2. Tests

```bash
cd tests/Anaya.GST.Tests
dotnet test
```

Expect: **186 tests total — 173 unit pass, 13 DB-gated**
(env `GST_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full filing → file → ledger → ITC →
reconciliation → difference → resolve flow, the unique constraints
(filing, IRN, e-way bill number) enforced by the DB, the tenant filter,
ledger totals (CLAIMED-only excludes reversed), and the inbox
exactly-once write against real Postgres. The Api tests prove the HTTP
flows below against a WebApplicationFactory with auth enforced.

## 3. One return period end to end

Get a token first (see §0), then Swagger: http://localhost:5013/swagger —
POST in this order, copying the `id` out of each response. Use one period
for the whole flow, e.g. `"2026-12"`.

1. Filing: `POST /api/gst-filings`
   `{"returnType":"GSTR3B","period":"2026-12"}` → 201, `status` DRAFT;
   copy `id` as `<filing-id>`. (A second filing with the same return type
   + period → **409**.)
2. File it: `POST /api/gst-filings/<filing-id>/file` → 200, `status`
   FILED, `filedAt` set. A FILED return is never edited or deleted:
   `PUT` or `DELETE` on it → **400**.
3. E-invoice: `POST /api/e-invoices`
   `{"invoiceId":"<sale-invoice-guid>","irn":"IRN-1","ackNumber":"ACK-1","ackDate":null}`
   → 201, `status` GENERATED. (A duplicate IRN → **409**. Cancel is a
   status transition — `POST /api/e-invoices/<id>/cancel` → CANCELLED;
   cancelling again → **400**.)
4. E-way bill: `POST /api/e-way-bills`
   `{"documentType":"INVOICE","documentId":"<sale-invoice-guid>","ewbNumber":"EWB-1","validFrom":null,"validTo":null}`
   → 201, `status` ACTIVE. (`POST /api/e-way-bills/<id>/mark-expired` →
   EXPIRED; cancelling an expired bill → **400**.)
5. Ledger entry: `POST /api/gst-ledger-entries`
   `{"documentId":"<supplier-invoice-guid>","documentType":"PURCHASE_INVOICE","cgst":0,"sgst":0,"igst":0,"itcClaimed":1000,"period":"2026-12"}`
   → 201. This states that 1000 of ITC is claimable against that supplier
   invoice. Ledger entries are append-only — a correction is a new entry.
6. ITC claim over the ledger: `POST /api/itc-claims`
   `{"supplierInvoiceId":"<supplier-invoice-guid>","itcAmount":1000.01}`
   → **400** (cumulative CLAIMED + new must not exceed what the ledger
   states for that document).
7. ITC claim within it: `POST /api/itc-claims`
   `{"supplierInvoiceId":"<supplier-invoice-guid>","itcAmount":600}` →
   201, `status` CLAIMED, `itcAmount` 600. (Reversing a claim frees its
   amount for a fresh claim — `POST /api/itc-claims/<id>/reverse` →
   REVERSED. There is no APPROVED state in the DDL, so none exists here.)
8. Reconciliation: `POST /api/reconciliations`
   `{"reconType":"GST","period":"2026-12"}` → 201, `status` OPEN; copy
   `id` as `<recon-id>`.
9. Difference: `POST /api/reconciliations/<recon-id>/mark-difference`
   `{"differenceAmount":75}` → 200, `status` DIFFERENCE,
   `differenceAmount` 75. (A zero difference is refused — use
   `mark-matched` instead.)
10. Resolve: `POST /api/reconciliations/<recon-id>/resolve` → 200,
    `status` MATCHED, `differenceAmount` 0, `resolvedBy` = your token's
    `sub` (the resolver is taken from the JWT, never from the body).
    Reconciliation is a recorded decision, not a computed proof — the
    DDL gives it no line items and no matching rule, so no matching
    algorithm is invented.

## 4. Verify in the database (the proof)

```sql
-- the period's records
SELECT return_type, period, status, filed_at FROM gst.gst_filings;
SELECT irn, status FROM gst.e_invoices;
SELECT ewb_number, status FROM gst.e_way_bills;
SELECT document_type, cgst, sgst, igst, itc_claimed FROM gst.gst_ledger_entries;
SELECT itc_amount, status FROM gst.itc_claims;
SELECT recon_type, period, status, difference_amount, resolved_by FROM gst.reconciliations;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM gst.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one FILED GSTR3B filing for 2026-12; one GENERATED e-invoice;
one ACTIVE e-way bill; one ledger entry with `itc_claimed` 1000; one
CLAIMED ITC claim of 600; one MATCHED reconciliation with
`difference_amount` 0 and `resolved_by` = your user id. Outbox shows
`GstFilingCreated`, `GstFilingSubmitted`, `EInvoiceIssued`,
`EWayBillGenerated`, `GstLedgerEntryRecorded`, `ItcClaimed`,
`ReconciliationCreated`, `ReconciliationDifferenceFound`,
`ReconciliationMatched` — each with the real aggregate id.
`status = PUBLISHED` within ~5 seconds if RabbitMQ is up (the relay polls
every 5s); `PENDING` if no broker is running. The same caveat as Finance
applies: the Api test asserts `OnlyContain(PENDING)` — if RabbitMQ *is*
running on your machine the relay flips rows to PUBLISHED on its
5-second pass, so that assertion can fail there while the service is
behaving correctly. The `inbox_events` table exists but stays empty:
GST publishes only and consumes nothing.

## 5. Notes and limits

- **ITC cap:** cumulative CLAIMED amount for a supplier invoice + the
  new claim must not exceed what the GST ledger states for that document
  (sum of `itc_claimed` across its ledger entries) → 400. A reversed
  claim frees its amount. Known limit, documented in the handler:
  read-then-write, so two concurrent claims could both pass the cap —
  the DDL carries no guard (same class as Finance's payment-cap race).
- **Lifecycles exactly as the DDL CHECKs:** filing DRAFT → FILED;
  e-invoice GENERATED → CANCELLED; e-way bill ACTIVE → EXPIRED /
  CANCELLED; ITC CLAIMED → REVERSED; reconciliation OPEN → MATCHED /
  DIFFERENCE → MATCHED. Nothing is edited or deleted once issued/filed.
- **No consumers, by design:** the tax legs arrive through this API.
  The two likely consumers (PosSaleCompleted / OrderConfirmed → ledger
  entry, Finance JournalEntryPosted → reconciliation input) need the
  tax-computation rules the DDL does not carry. `IInboxStore` exists
  anyway for the first consumer.
- **No idempotency keys in this service** — the DDL has no
  `idempotency_key` column on any GST table, so there is no replay path;
  duplicates are 409s.
- **Tests:** 186 total (173 unit + 13 DB-gated, env
  `GST_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 13 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `gst-api` is in `docker-compose.yml` (port 5013,
  database `anaya_gst` on the shared `postgres` container).
- **Verification corrections (GST):** the Infra agent's report said 11
  events and the Tests agent's said 18 Api paths — both wrong, verified
  on disk: **13 events** and **20 paths / 29 operations**. The GST
  Domain + Application projects were missing from `Anaya.sln` (the D+A
  agent did not add them and the Infra agent wrongly reported they had);
  Rio added them and re-verified the whole solution builds 0 errors.

## Slice 12 addendum — GST ledger/ITC/GSTR (live proof on Babi's machine)

Preconditions: run Slice 12 DDL block (13_gst) once; re-seed
permissions (89) + re-login; GST consumer queues appear (`gst.*`, 4).

1. Create registration: invalid GSTIN/checksum refused; REGULAR and
   COMPOSITION both save; duplicate GSTIN conflicts.
2. POS sale + order invoice → output ledger entries with HSN lines,
   place of supply, split from snapshot; manual POS_SALE ledger entry
   with caller-stated split refused.
3. Supplier invoice approved → input ledger + ITC claim once; same-state
   CGST/SGST, inter-state IGST; missing GSTIN/registration → mismatch
   case, no guessed split; composition registration claims no ITC.
4. Refund with tax snapshot → credit note + credit-note ledger entry;
   refund without snapshot → mismatch case, no credit note guessed.
5. Summary + HSN summary for period match ledger; net payable /
   ITC carried forward correct.
6. Generate GSTR-1 and GSTR-3B → validation notes listed (missing HSN,
   open mismatches, composition+ITC); JSON export downloads; mark
   filed with ARN; filed return cannot regenerate/edit.
7. Import GSTR-2B rows (same importKey = duplicates) → run ITC match:
   exact matches clear, amount/invoice breaks open mismatch cases,
   unmatched 2B lines cased; resolve/accept works.
8. Block an ITC claim → reversed with reason; claim past 180 days from
   invoice date appears in reversal-due list.
9. Queue e-invoice + e-way bill → provider NOT_CONFIGURED, payload
   stored, retry increments, cancel works; nothing sent to any portal.
10. `/app/gst` loads live per period; nav hidden without `gst.read`;
    file/ITC actions gated by `gst.file`/`gst.itc.manage`.
