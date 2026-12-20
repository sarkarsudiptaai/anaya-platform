# Exceptions (5015) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Exceptions end to end: anomaly events, exception cases, case
notes, AI recommendations, AI approvals and audit events.

This service is where Anaya's human-approval non-negotiable lives in
code: an AI recommendation is a proposal only. A person approves or
rejects it, the decision is recorded in the same unit of work as the
status change, and approval does NOT apply the recommendation — it
creates a follow-on document elsewhere, and EXECUTED is recorded by the
system that created it. No detection rule and no consumer is invented
here: anomalies arrive through this API from whatever detector raises
them. Babi's AI direction (2026-12-20, superseding 2026-12-04): no
Python — home-grown frugal SLMs with C# agents in a future phase
(in-module user-assistant chatbot while working; AI-enabled search over
content/text separately). This service is the API those C# SLM agents
plug into as callers; Slice 13 detection is deterministic rules.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_exceptions`
  - `psql -d anaya_exceptions -f sql/15_exceptions.sql` (8 tables, schema `exceptions`)
- `sql/15_exceptions.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `exceptions.read` / `exceptions.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Exceptions: `docker compose up -d exceptions-api` (port 5015),
  or run the Api from the project folder:
  `dotnet run --project src/Services/Exceptions/Anaya.Exceptions.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5015).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **23 `/api` paths,
  29 operations** across 6 controllers.
- Anonymous `GET /api/anomaly-events`, `/api/exception-cases` → 401 (the
  fallback authenticated-user policy). A token with only `exceptions.read`
  calling `POST /api/anomaly-events` → 403.

## 2. Tests

```bash
cd tests/Anaya.Exceptions.Tests
dotnet test
```

Expect: **183 tests total — 169 unit pass, 14 DB-gated**
(env `EXCEPTIONS_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full anomaly → case → note → recommendation →
approve → mark-executed → audit flow, the case-number unique constraint
enforced by the DB, the tenant filter, both in-service FKs
(`case_notes.case_id → exception_cases`, `ai_approvals.recommendation_id
→ ai_recommendations`, both Restrict), and the inbox exactly-once write
against real Postgres. The Api tests prove the HTTP flows below against
a WebApplicationFactory with auth enforced.

## 3. One exception cycle end to end

Get a token first (see §0), then Swagger: http://localhost:5015/swagger —
POST in this order, copying the `id` out of each response. Use one entity
id for the whole flow (any Guid — the sale/order it points at lives in
POS/Orders; Exceptions does not validate it across services).

1. Anomaly: `POST /api/anomaly-events`
   `{"ruleCode":"A03","entityType":"POS_SALE","entityId":"<entity-id>","severity":"HIGH","payload":"{\"saleId\":\"S-1\"}"}`
   → 201, `status` OPEN; copy `id` as `<anomaly-id>`. `ruleCode` is a
   string the detector supplies — R4's A01–A09 are rule descriptions,
   not executable rules in this schema, so no rule is validated here.
   An anomaly once raised is never edited and never deleted.
2. Investigate: `POST /api/anomaly-events/<anomaly-id>/start-investigation`
   → 200, INVESTIGATING. Investigation is a working state, not a gate —
   Resolve/Dismiss are allowed from OPEN or INVESTIGATING. (No outbox
   event is emitted for starting an investigation.)
3. Resolve: `POST /api/anomaly-events/<anomaly-id>/resolve` → 200,
   RESOLVED. (Dismiss works the same way; resolve-after-dismiss → **400**.)
4. Case: `POST /api/exception-cases`
   `{"caseNumber":"CASE-1","sourceType":"ANOMALY","sourceId":"<anomaly-id>","title":"Refund fraud suspected","assignedTo":null}`
   → 201, `status` OPEN; copy `id` as `<case-id>`. The case number is
   unique per tenant (a second case with the same number → **409**).
5. Assign: `POST /api/exception-cases/<case-id>/assign`
   `{"assignedTo":"<your-user-id>"}` → 200, `assignedTo` your user id.
6. Note: `POST /api/case-notes`
   `{"caseId":"<case-id>","note":"Checked the till tape."}` → 201. The
   author is taken from your token's `sub` claim, never from the body.
   Notes are append-only — never edited, never deleted — and a CLOSED
   case takes no more notes (**400**). List them nested:
   `GET /api/exception-cases/<case-id>/notes` → `total` 1.
7. Recommendation: `POST /api/ai-recommendations`
   `{"recommendationType":"PRICE","entityId":"<entity-id>","payload":"{\"sku\":\"X\",\"price\":95}","confidence":87.5}`
   → 201, `status` PENDING; copy `id` as `<recommendation-id>`.
   `confidence` is read as a percentage 0–100 — the DDL carries no scale
   for it, so the percentage reading is a documented assumption, to
   confirm at Phase 7. Type is one of STOCK / PRICE / PAYMENT / FINANCE.
8. Approve: `POST /api/ai-recommendations/<recommendation-id>/approve`
   `{"reason":"Margin checked."}` → 200, APPROVED. The approver is your
   token's `sub` — check `GET /api/ai-approvals?recommendationId=<recommendation-id>`
   → `total` 1, `decision` APPROVED, `approver` your user id. Approval
   writes the decision row in the same unit of work as the status change,
   and it does NOT apply the recommendation. A second approval → **400**
   (one decision per recommendation); approve-after-reject → **400**.
9. Mark executed: `POST /api/ai-recommendations/<recommendation-id>/mark-executed`
   → 200, EXECUTED. Only an APPROVED recommendation can be marked
   executed (from PENDING → **400**). This is recorded by the system
   that created the follow-on document — approval alone never executes.
10. Audit: `POST /api/audit-events`
    `{"actorId":"<your-user-id>","action":"CASE_CLOSED","entityType":"ExceptionCase","entityId":"<case-id>","beforePayload":null,"afterPayload":null}`
    → 201. Audit rows are append-only records (RQ-53 trail) — never
    edited or deleted, and no outbox event is emitted for them (the audit
    row IS the record).

## 4. Verify in the database (the proof)

```sql
-- the cycle's records
SELECT rule_code, severity, status FROM exceptions.anomaly_events;
SELECT case_number, status, assigned_to FROM exceptions.exception_cases;
SELECT note, author FROM exceptions.case_notes;
SELECT recommendation_type, confidence, status FROM exceptions.ai_recommendations;
SELECT decision, approver FROM exceptions.ai_approvals;
SELECT action, actor_id FROM exceptions.audit_events;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM exceptions.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one HIGH A03 anomaly RESOLVED; one case CASE-1 OPEN, assigned
to you; one note by you; one PRICE recommendation EXECUTED at confidence
87.5; one APPROVED decision by you; one CASE_CLOSED audit row. Outbox
shows `AnomalyDetected`, `AnomalyResolved`, `ExceptionCaseOpened`,
`ExceptionCaseAssigned`, `CaseNoteAdded`, `AiRecommendationMade`,
`AiRecommendationApproved`, `AiRecommendationExecuted` — each with the
real aggregate id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is
up (the relay polls every 5s); `PENDING` if no broker is running. The same
caveat as Finance/GST/Planning applies: the Api test asserts
`OnlyContain(PENDING)` — if RabbitMQ *is* running on your machine the
relay flips rows to PUBLISHED on its 5-second pass, so that assertion can
fail there while the service is behaving correctly. The `inbox_events`
table exists but stays empty: Exceptions publishes only and consumes
nothing.

## 5. Notes and limits

- **Human approval is the core rule:** a recommendation is a proposal
  only — creation applies nothing; Approve/Reject writes the `AiApproval`
  decision row in the same unit of work as the status change; approval
  does NOT apply the recommendation; EXECUTED is recorded by the system
  that created the follow-on document. This is the non-negotiable in
  code form.
- **No detection rules, no consumers, by design:** anomalies arrive
  through this API from whatever detector raises them. A consumer on
  Inventory's `InventoryStockAdjusted` or Planning's `ForecastEvaluated`
  would need the detection rule itself, and the DDL carries no rule
  definitions. When detection rules are formalized as executable rules,
  add consumers then (likely sources: Inventory stock adjustments, POS
  voids/discounts, Procurement invoice mismatches, Planning forecast
  evaluations). Babi's AI direction (2026-12-20): home-grown frugal
  SLMs with C# agents later (no Python); they plug in here as callers.
- **No idempotency keys in this service** — the DDL has none, so there
  is no replay path; duplicates (case number) are 409s.
- **Deletes guarded** — a case deletes only while OPEN (a worked case is
  history, 409 otherwise); close only from RESOLVED, records ClosedAt,
  terminal. No deletes for anomalies, notes, recommendations, approvals
  or audit events. A case's title is the only editable field, only while
  OPEN/INVESTIGATING.
- **Tests:** 183 total (169 unit + 14 DB-gated, env
  `EXCEPTIONS_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 14 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `exceptions-api` is in `docker-compose.yml` (port 5015,
  database `anaya_exceptions` on the shared `postgres` container).
  **Compose fix (2026-12-04, verified here):** the `gst-api`,
  `planning-api` and `exceptions-api` blocks had been placed *after* the
  `volumes:` header, so they parsed as volume definitions, not services
  — `docker compose up -d gst-api` / `planning-api` / `exceptions-api`
  would have failed with "no such service". All three blocks now sit
  under `services:` (19 services total; volumes only `pgdata`,
  `pgdata-identity`, `kcdata`), verified by YAML parse. The GST and
  Planning exit checks' compose instructions now work as written.
- **Verification note:** the Tests agent's report said the full-flow
  test covers the anomaly → case → note → recommendation → approve →
  mark-executed → audit flow — verified on disk in
  `ExceptionsApiTests.cs` lines 203–327.

## Slice 13 addendum — deterministic detection + human gate (2026-12-20, NOT live-proven)
Run Slice 13 block in `sql/15_exceptions.sql` once; re-seed permissions
(95) + re-login. Verify: `POST /api/engines/rules`
(exceptions.rule.manage) saves a CASH_VARIANCE rule; `POST
/api/engines/evaluate` with a value over threshold opens anomaly + case
with severity/SLA, repeat same day correlates (no duplicate case);
`GET /api/engines/approvals-inbox` lists pending approvals + open cases;
propose → approve by proposer is refused (maker-checker), approve by
checker → execute emits instruction, rollback emits before-image;
unapproved execute is refused; `POST /api/engines/sla-sweep` escalates
breached cases and auto-closes idle resolved ones; audit ingest twice
then `GET /api/engines/audit/verify` reports intact. Future C# SLM
agents submit proposals here as callers — no model runs in this slice.
