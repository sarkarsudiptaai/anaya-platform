# Anaya.GST.Tests

Tests for the GST service (5013) — GST return filings, e-invoices,
e-way bills, the GST ledger, input tax credit claims and reconciliation
runs — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from Finance. |
| `DomainTests.cs` | 58 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the filing lifecycle (DRAFT → FILED, filed returns never edited or deleted); the e-invoice lifecycle (GENERATED → CANCELLED, never edited); the e-way bill lifecycle (ACTIVE → EXPIRED / CANCELLED, never edited, validity window ValidTo ≥ ValidFrom); the ledger rule (amounts never negative, append-only); the ITC lifecycle (CLAIMED → REVERSED, no APPROVED state in the DDL); the reconciliation lifecycle (OPEN → MATCHED / DIFFERENCE → MATCHED by a named person, zero difference is a match). |
| `HandlerTests.cs` | 73 unit | Every command + query (17 commands, 12 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, the filing duplicate (return type + period) and the e-invoice IRN / e-way bill number duplicates, the ITC cap (cumulative CLAIMED + this claim must not exceed what the ledger states for the document; a reversed claim frees its amount; a claim with no ledger entry is refused), the reconciliation rules (zero difference refused, resolve records the resolver, non-OPEN runs never deleted), and the list filters for all six aggregates. GST has no consumers, so there are no consumer facts. |
| `ValidatorTests.cs` | 29 unit | One fact per validator (17 commands + 12 queries), asserting the `Request.*` property names FluentValidation reports. |
| `GstDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: GST filing round-trip + outbox row, the full filing → file → ledger → ITC claim → reconciliation → difference → resolve flow, unique constraints enforced by the database (filing per return type + period, IRN, e-way bill number), tenant filter hiding other tenants' rows, ledger totals (ITC stated per document, CLAIMED-only total excluding reversed claims), `EfInboxStore` exactly-once (second recording returns false). |
| `GstApiTests.cs` | 13 (6 unit + 7 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, the full GST lifecycle over HTTP (filing → file → e-invoice → e-way bill → ledger → ITC claim with an over-ledger claim refused → reconciliation → difference → resolve with ResolvedBy = the token's sub claim, with the outbox rows), the filing flow (update, duplicate 409, delete guards on a FILED return), the e-invoice flow (cancel, cancel-again 400, duplicate IRN 409), the e-way bill flow (mark-expired, cancel-after-expired 400), the ITC reversal flow (reverse frees the amount), the reconciliation delete guards and unknown-id 404, and the paged list shape. |

Totals: **186 tests** — **173 unit + 13 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 173, `grep -c '^\s*\[RequiresPostgres\]'` = 13;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.GST.Tests/Anaya.GST.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/13_gst.sql applied):
$env:GST_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_gst;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.GST.Tests/Anaya.GST.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `GST_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/13_gst.sql`
(8 tables: `gst_filings`, `e_invoices`, `e_way_bills`,
`gst_ledger_entries`, `itc_claims`, `reconciliations`, `outbox_events`,
`inbox_events` — schema `gst`). No EF migrations — the SQL file owns the
schema; run it against the test database before the DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `Remove` takes effect immediately (EF Core queries exclude Deleted
  entities). `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `gst.read`/`gst.write` perms) — GST only validates Identity's tokens,
  it never logs anyone in, so no Identity service or Keycloak is needed.
- **GST has no consumers.** It publishes 13 events
  (`GstFilingCreated`, `GstFilingSubmitted`, `EInvoiceIssued`,
  `EInvoiceCancelled`, `EWayBillGenerated`, `EWayBillCancelled`,
  `EWayBillExpired`, `GstLedgerEntryRecorded`, `ItcClaimed`,
  `ItcClaimReversed`, `ReconciliationCreated`, `ReconciliationMatched`,
  `ReconciliationDifferenceFound`) and consumes none; the only hosted
  service is the OutboxRelayWorker. `IInboxStore` / `EfInboxStore`
  exist only because Infrastructure implements the interface (the
  Warehouse lesson) and the DB tests prove it records exactly once. A
  consumer on Finance's `JournalEntryPosted` or POS's `PosSaleCompleted`
  would need the tax-computation rules (which rate applies to which
  document, and how the CGST/SGST/IGST split is decided), and the DDL
  carries no rate table, no HSN-rate mapping and no place-of-supply rule,
  so none is invented here.
- **No idempotency keys anywhere in this service** — no create carries
  one, so there is no replay path and no `IsReplay` handling (unlike
  Finance's `CreateJournalEntry`). Duplicates are 409s, not replays.
- **No tax computation is invented.** The ledger records the amounts the
  operator or the calling system states; no slab rates or HSN codes are
  seeded (the sql/13 header says they come from the master-data freeze).
  E-invoice and e-way bill generation against government portals is an
  external integration — placeholders only, no live portal calls, per
  Babi's standing decision.
- **Filing figures are as filed** — this service records the filing, it
  does not recompute the return from the ledger (no recomputation rule
  exists in the DDL).
- **Reconciliation is a recorded decision, not a computed proof** — the
  DDL gives it no line items and no matching rule, so no matching
  algorithm is invented; the operator records the outcome and a person
  resolves a difference (recorded in `ResolvedBy`, from the JWT sub
  claim).
- **ITC cap is read-then-write** — two concurrent claims against the same
  invoice could both pass the cap; the DDL carries no guard and this
  codebase takes no row locks in handlers. Documented in the handler, not
  tested (a race cannot be proven with the in-memory fakes). Same class
  as Finance's payment-cap race.
- **Reconciliation duplicate is a handler-level convention** — the DDL
  carries no unique constraint on reconciliations, so there is no 23505
  race fallback for it (unlike filings, IRNs and e-way bill numbers,
  which do have one).
