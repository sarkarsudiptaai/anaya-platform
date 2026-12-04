# Anaya.Exceptions.Tests

Tests for the Exceptions service (5015) — anomaly events, human-owned
exception cases and their notes, AI recommendations with human approval,
and the append-only audit trail — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from Planning. |
| `DomainTests.cs` | 73 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the anomaly lifecycle (OPEN → INVESTIGATING → RESOLVED, or OPEN/INVESTIGATING → DISMISSED — an anomaly once raised is never edited, only moved); the case lifecycle (OPEN → INVESTIGATING → RESOLVED → CLOSED — only the title is editable, and only while the case is being worked; closing records ClosedAt and is terminal); the case note (append-only, never edited, never deleted); the AI recommendation lifecycle (PENDING → APPROVED → EXECUTED, or PENDING → REJECTED — a person approves or rejects, approval never applies anything, only an APPROVED recommendation can be marked EXECUTED); the approval decision (a recorded decision, never edited, never deleted); the audit event (append-only per RQ-53, never changed, only added). |
| `HandlerTests.cs` | 54 unit | Every command + query (17 commands, 12 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, the case-number duplicate, the closed-case note refusal, the second-approval refusal (one decision per recommendation), the approval row written in the same unit of work as the status change, and the list filters for all six aggregates. Exceptions has no consumers, so there are no consumer facts. |
| `ValidatorTests.cs` | 29 unit | One fact per validator (17 commands + 12 queries), asserting the `Request.*` property names FluentValidation reports. |
| `ExceptionsDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: anomaly round-trip + outbox row, the full anomaly → case → note → recommendation → approve → mark-executed → audit flow, the unique constraint enforced by the database (case number per tenant), the tenant filter hiding other tenants' rows, the two in-service FKs (case_notes.case_id → exception_cases.id and ai_approvals.recommendation_id → ai_recommendations.id, both Restrict) enforced by the database, `EfInboxStore` exactly-once (second recording returns false). |
| `ExceptionsApiTests.cs` | 14 (6 unit + 8 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, the full Exceptions lifecycle over HTTP (anomaly → start-investigation → resolve → case → assign → note → recommendation → approve with approver = the token's sub claim → mark-executed → audit record, with the outbox rows), the anomaly flow (dismiss from OPEN, resolve/start-investigation after dismiss refused), the case flow (duplicate number 409, update, delete guards, close from OPEN refused), the recommendation flow (reject with reason, approve after reject refused, mark-executed from PENDING refused), the case-notes flow (note on a missing case 404, note on a CLOSED case refused), the audit flow (record, list by actor), unknown-id 404s on all six aggregates, and the paged list shape. |

Totals: **183 tests** — **169 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 169, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Exceptions.Tests/Anaya.Exceptions.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/15_exceptions.sql applied):
$env:EXCEPTIONS_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_exceptions;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Exceptions.Tests/Anaya.Exceptions.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `EXCEPTIONS_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/15_exceptions.sql`
(8 tables: `anomaly_events`, `exception_cases`, `case_notes`,
`ai_recommendations`, `ai_approvals`, `audit_events`,
`outbox_events`, `inbox_events` — schema `exceptions`). No EF migrations — the
SQL file owns the schema; run it against the test database before the
DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `Remove` takes effect immediately (EF Core queries exclude Deleted
  entities). `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `exceptions.read`/`exceptions.write` perms) — Exceptions only validates
  Identity's tokens, it never logs anyone in, so no Identity service or
  Keycloak is needed.
- **Exceptions has no consumers.** It publishes 12 events
  (`AnomalyDetected`, `AnomalyResolved`, `AnomalyDismissed`,
  `ExceptionCaseOpened`, `ExceptionCaseAssigned`,
  `ExceptionCaseResolved`, `ExceptionCaseClosed`, `CaseNoteAdded`,
  `AiRecommendationMade`, `AiRecommendationApproved`,
  `AiRecommendationRejected`, `AiRecommendationExecuted`) and consumes
  none; the only hosted service is the OutboxRelayWorker. `IInboxStore` /
  `EfInboxStore` exist only because Infrastructure implements the
  interface (the Warehouse lesson) and the DB tests prove it records
  exactly once. A consumer would need the detection rule itself (which
  rule fires on which event payload, and with what severity), and the DDL
  carries no rule definitions — rule_code is a string the detector
  supplies — so none is invented here.
- **No idempotency keys anywhere in this service** — no create carries
  one, so there is no replay path and no `IsReplay` handling (unlike
  Finance's `CreateJournalEntry`). Duplicates are 409s, not replays.
- **No detection rule is invented.** An anomaly is a record a detector
  raises; the rule code is a string the detector supplies and the payload
  is the detector's JSON document. Confidence on a recommendation is a
  percentage, 0–100 — the DDL carries no scale for it, so the percentage
  reading is a documented assumption, TO CONFIRM at Phase 7.
- **Human approval never applies anything.** Approval or rejection is a
  recorded decision (an `AiApproval` row in the same unit of work as the
  recommendation's status change); the follow-on document is created
  elsewhere, and EXECUTED is recorded by the system that created it
  through mark-executed.
- **The outbox `OnlyContain(PENDING)` assertion in the Api full-flow
  test** holds only while no RabbitMQ broker is running: if RabbitMQ is
  up on the test machine, the relay flips rows to PUBLISHED on its
  5-second pass and that assertion fails while the service behaves
  correctly (same caveat as Finance's, Customer's and Planning's
  identical assertions).
- **Solution registration verified:** `dotnet sln list` shows all four
  Exceptions src projects (Domain, Application, Infrastructure, Api)
  plus this test project — the D+A track did register its projects,
  unlike GST, where the Tests agent had to report the gap.
