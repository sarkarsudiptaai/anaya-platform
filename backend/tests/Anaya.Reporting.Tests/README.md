# Anaya.Reporting.Tests

Tests for the Reporting service (port 5016) — the analytics service.
MongoDB, not PostgreSQL: the database is `anaya_reporting`, there is no
SQL file for this service, and there are no EF/Npgsql packages here.

## What this service is

Reporting stores **snapshots from D8** (the 52 KPIs K01–K52 and 24
reports R01–R24 from `REPORTING_D8_EXTRACT.md`), fed by 12 consumers
over the 18 events other services publish. It computes nothing new:

- **No new formulas.** `KpiValueDerivation.Derive` implements only the
  D8 formulas the event payloads carry the inputs for (K01/K02/K04
  net sales, K05 units sold, K08/K09 averages, K13 stock cover,
  K24 price variance, K26 mismatch rate, K47 WAPE). Everything else
  records its components and leaves `Value` null — the missing input
  is named in `KpiCoverage.Notes`, never silently dropped.
- **No Python AI here.** Anomaly detection, recommendation workflows,
  RAG search and the NLP chatbot are a later, Python-based layer
  (Babi's decision, 2026-12-04). Exceptions (5015) already carries
  the human-approval gate; this service only records what detectors
  and evaluators send it through the API.

## Files and counts

| File | Tests | Covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 | Shared-kernel `Result`/`Error`/`Pagination` (copied from Planning). |
| `DomainTests.cs` | 37 | All 6 document classes: factories + every validation failure, `Id = Guid.NewGuid()` first line (outbox aggregate id proof), `KpiValue` update modes (ADDITIVE sums, SNAPSHOT replaces, RECORDED holds null value), derivation formulas, dashboard/dashlet lifecycles, `PeriodKeys` (2026-12-04 = ISO week 49). |
| `HandlerTests.cs` | 50 | All 8 commands + 11 queries + all 12 consumers against hand-written in-memory fakes (Mongo semantics: Add/Update/Remove write immediately, no change tracker). Wrong-state → 400, uniqueness/in-use → 409, outbox rows carry the real aggregate id, redelivery is a no-op via the inbox, and the K47 sale-then-evaluation collision is documented as observed behaviour. |
| `ValidatorTests.cs` | 22 | One fact per validator (19: 8 commands + 11 queries) asserting the `Request.*` / `Paging.*` property names, plus 3 well-formed positive controls. |
| `ReportingDbTests.cs` | 9 (DB-gated) | Real Mongo: 52 + 24 seed, sale → aggregate → recompute flow, unique indexes, tenant filter, inbox exactly-once, dashboard/dashlet round-trip in position order, version increment on replace. |
| `ReportingApiTests.cs` | 12 (8 unit + 4 DB-gated) | WebApplicationFactory: /health 200, /health/ready 503 without Mongo, anonymous → 401, read-only → 403, invalid body → 400, plus a DB-gated full flow over HTTP (seed → sale → KPI value → recompute → snapshot → dashboard → dashlet → with-dashlets) and outbox-event assertions. The request bodies in the flow are the source for the exit check. |

**Total: 137 tests — 124 unit + 13 DB-gated** (counted on disk:
`[Fact]` 124, `[RequiresMongo]` 13, no `[Theory]`).
DB-gated tests skip without a connection string; unit tests run anywhere.

## Running

```powershell
# Unit tests only (no database needed)
dotnet build tests\Anaya.Reporting.Tests\Anaya.Reporting.Tests.csproj -c Release

# DB-gated tests too: point at a Mongo (local mongod is fine)
$env:REPORTING_TEST_CONNECTION = "mongodb://localhost:27017/anaya_reporting"
dotnet test tests\Anaya.Reporting.Tests\Anaya.Reporting.Tests.csproj -c Release
```

`dotnet test` cannot run in the build VM used here (vstest's
localhost TCP hangs — an environment limit, not a code problem);
Babi's machine is unaffected. The test project is verified here by
compile only: `dotnet build` must report **0 warnings, 0 errors**.

## Notes for the reader

- **Fakes mirror Mongo, not EF.** `InMemoryRepository<T>` writes
  immediately (Add inserts, Update replaces, Remove deletes) because
  the real `MongoRepository<T>` has no change tracker. The Planning
  staging fake would break the loyalty consumer, which creates the
  K43 row in `EnsureSeenAsync` and adds to it in the same call.
- **Tenant filter in the fakes is not enforced** — the real
  `MongoRepository<T>` enforces it in the base; the tenant-filter
  fact lives in `ReportingDbTests` against real Mongo.
- **Guids in the fixture filter on the Guid value**, never its string
  form (the driver stores Guids as BSON binary; the default element
  name convention keeps property names as-is, so the field is
  `"TenantId"`).
- **Event ids are the idempotency keys.** Consumers record
  `<EventName>:<source id>` in the inbox; a redelivery returns
  Success with no second write. Two consumers have documented
  collision limits in the design spec: cycle-count adjustments with
  a null `AdjustmentId`, and loyalty movements with no transaction
  id — same key in the same tick would collide.
- **K47 collision (documented, not a test failure).** The sale
  consumer writes K47 `actualQty` (ADDITIVE) and the evaluation
  consumer writes K47 `wape`/`bias` (RECORDED, replace). On the same
  (K47, period, SKU/store) key the evaluation's replace wipes
  `actualQty`; the value is still WAPE. See
  `HandlerTests.ForecastEvaluatedConsumer_ReplacesSaleActuals_OnSameKey`.
