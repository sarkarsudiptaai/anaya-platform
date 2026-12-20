# Integration (5017) — Exit Check

Service: **Integration** — external systems, configs, webhooks, import/export jobs.
Port **5017**. Database `anaya_integration` (PostgreSQL, `sql/16_integration.sql` — 8 tables,
schema `integration`). Permissions: `integration.read` (list/get), `integration.write`
(everything else). Tests: **206 total (192 unit + 14 DB-gated, env
`INTEGRATION_TEST_CONNECTION`)**.

**Placeholder position (Babi's decision, 2026-12-04):** external integrations stay as
placeholders — interfaces + config only, no live vendor calls. Webhook deliveries are
RECORDED through this API; nothing here sends an HTTP request. The swappable seam is
`IWebhookDispatcher`, whose default is the log-only implementation: it logs the
would-be dispatch and reports not-delivered. No handler calls it yet — the dispatcher
worker that will use it does not exist yet.

## 0. Prerequisites

- PostgreSQL running; `sql/16_integration.sql` applied to a database named
  `anaya_integration` (8 tables: external_systems, integration_configs, webhooks,
  webhook_deliveries, import_jobs, export_jobs, outbox_events, inbox_events).
- `dotnet test tests/Anaya.Integration.Tests -c Release` with `INTEGRATION_TEST_CONNECTION`
  set to the Postgres connection string (DB-gated 14 skip cleanly without it).
- A platform JWT from Identity/Keycloak with `integration.read` + `integration.write`
  (see IDENTITY_EXIT_CHECK.md). Replace `<token>` below.
- RabbitMQ optional: with it running, the outbox relay publishes on `anaya.events`;
  without it, outbox rows stay PENDING and the service still works.

## 1. Start the service

```powershell
cd src\Services\Integration\Anaya.Integration.Api
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --urls http://localhost:5017
```

Or `docker compose up -d integration-api` (service `integration-api`, port 5017,
database `anaya_integration` on the shared postgres container).

## 2. Health

```
GET http://localhost:5017/health        -> 200
GET http://localhost:5017/health/ready  -> 200 (with DB up; 503 without)
GET http://localhost:5017/swagger/v1/swagger.json -> 200
GET http://localhost:5017/api/external-systems (no token) -> 401
```

Swagger lists 25 `/api` paths + `/health` = 26 paths, 37 API operations + health = 38.

## 3. External system → config → webhook (the register flow)

```powershell
$h = @{ Authorization = "Bearer <token>"; "Content-Type" = "application/json" }

# 3a. Register an external system (201, status ACTIVE)
$sys = Invoke-RestMethod http://localhost:5017/api/external-systems -Method Post -Headers $h -Body (@{
  code = "PAY-GW"; name = "Payment Gateway"; systemType = "PAYMENT"
  baseUrl = "https://pay.example.com" } | ConvertTo-Json)
$sys.status  # ACTIVE
$sid = $sys.id

# 3b. Same code again -> 409 (code unique per tenant)
# 3c. Deactivate then activate -> 200 each; activate an ACTIVE system -> 400

# 3d. Config: a secret is a REFERENCE (vault path), never the raw value (201)
$cfg = Invoke-RestMethod http://localhost:5017/api/integration-configs -Method Post -Headers $h -Body (@{
  externalSystemId = $sid; configKey = "api.key"
  configValue = "vault://pay/api-key"; isSecret = $true } | ConvertTo-Json)
$cfg.isSecret  # True

# 3e. Same key on the same system again -> 409

# 3f. Webhook (201, status ACTIVE). eventType is the Anaya event it forwards.
$wh = Invoke-RestMethod http://localhost:5017/api/webhooks -Method Post -Headers $h -Body (@{
  externalSystemId = $sid; eventType = "PosSaleCompleted"
  targetUrl = "https://pay.example.com/hook" } | ConvertTo-Json)
$wh.status  # ACTIVE
$wid = $wh.id
```

## 4. Webhook delivery — recorded, never re-sent

```powershell
# 4a. Record a delivery (201, status PENDING, attempts 0). NOTHING is sent here.
$del = Invoke-RestMethod http://localhost:5017/api/webhook-deliveries -Method Post -Headers $h -Body (@{
  webhookId = $wid; payload = '{"saleId":"S-1"}' } | ConvertTo-Json)
$del.status    # PENDING
$del.attempts  # 0
$did = $del.id

# 4b. Report the outcome (200, DELIVERED, attempts 1, deliveredAt stamped)
Invoke-RestMethod http://localhost:5017/api/webhook-deliveries/$did/mark-delivered -Method Post -Headers $h
# 4c. Mark delivered again -> 400 (terminal; a retry is a NEW delivery row)
# 4d. A failed delivery: record another, then mark-failed with a body {"error":"..."} -> 200 FAILED
# 4e. Delete the webhook while deliveries exist -> 409
```

## 5. Import job → start → progress → complete

```powershell
$imp = Invoke-RestMethod http://localhost:5017/api/import-jobs -Method Post -Headers $h -Body (@{
  source = "FILE"; entityType = "SKU"; totalRows = 100 } | ConvertTo-Json)
$iid = $imp.id  # status PENDING

Invoke-RestMethod http://localhost:5017/api/import-jobs/$iid/start -Method Post -Headers $h
# -> 200 RUNNING
Invoke-RestMethod http://localhost:5017/api/import-jobs/$iid/progress -Method Put -Headers $h -Body (@{
  processedRows = 95; failedRows = 5; totalRows = $null } | ConvertTo-Json)
# -> 200, processedRows 95, failedRows 5
# Progress where processed + failed > total -> 400
Invoke-RestMethod http://localhost:5017/api/import-jobs/$iid/complete -Method Post -Headers $h
# -> 200 COMPLETED
# Complete again -> 400. Jobs are history: never edited outside their lifecycle, never deleted.
```

## 6. Export job → start → complete (file location required)

```powershell
$exp = Invoke-RestMethod http://localhost:5017/api/export-jobs -Method Post -Headers $h -Body (@{
  entityType = "SKU" } | ConvertTo-Json)
$eid = $exp.id

Invoke-RestMethod http://localhost:5017/api/export-jobs/$eid/start -Method Post -Headers $h
# -> 200 RUNNING
# Complete WITHOUT fileLocation -> 400
Invoke-RestMethod http://localhost:5017/api/export-jobs/$eid/complete -Method Post -Headers $h -Body (@{
  fileLocation = "/exports/sku-2026-12-04.csv" } | ConvertTo-Json)
# -> 200 COMPLETED, fileLocation echoed back
```

## 7. Outbox — the 11 events

After steps 3–6, the `outbox_events` table (tenant = yours) contains:

| Event | When |
|---|---|
| ExternalSystemRegistered | step 3a |
| WebhookRegistered | step 3f |
| WebhookDeliveryRecorded | step 4a |
| WebhookDeliveryDelivered | step 4b |
| WebhookDeliveryFailed | step 4d |
| ImportJobStarted / ImportJobCompleted / ImportJobFailed | step 5 |
| ExportJobStarted / ExportJobCompleted / ExportJobFailed | step 6 |

No event on: config create/update/delete, system/webhook activate/deactivate, system
update/delete, delivery record progress, or import/export job creation. **No service
consumes these events today** — they exist for the vendor adapters and the future
Python analytics layer. This service itself has **no consumers**.

## 8. Delete guards

- External system with configs or webhooks → 409. Delete the config, then the webhook
  (webhook with deliveries → 409), then the system → 204.
- Configs delete freely (no children) → 204; deleting a config frees the system delete.
- Import/export jobs: no delete at all.

## 9. What is NOT verified here

- `dotnet test` — never ran in this VM (vstest localhost TCP hangs); run it on your
  machine. DB-gated 14 need `INTEGRATION_TEST_CONNECTION` + `sql/16_integration.sql`.
- Authenticated calls, outbox publish to RabbitMQ, DB-backed behaviour — need your
  Postgres + RabbitMQ + Keycloak. This exit check is the runbook for exactly that.
- The Api full-flow test asserts outbox rows `OnlyContain(PENDING)` — if RabbitMQ is
  running, the relay flips rows to PUBLISHED within ~5s and that assertion fails while
  the service behaves correctly (same caveat as Finance/GST/Customer/Planning/
  Exceptions/Reporting).
- The system-code / config-key 23505 race fallbacks cannot be proven by the in-memory
  fakes (they never throw `DbUpdateException`); the database unique indexes are the
  guard, proven in the DB tests.
- No idempotency keys in this service — the DDL has none, so there is no replay path;
  duplicates are 409s.

## 10. Quick reference — surface

- Entities (6, all IAuditable): ExternalSystem, IntegrationConfig, Webhook,
  WebhookDelivery, ImportJob, ExportJob.
- Commands (25): ExternalSystems 5 (Create/Update/Activate/Deactivate/Delete),
  IntegrationConfigs 3 (Create/Update/Delete), Webhooks 5
  (Create/Update/Activate/Deactivate/Delete), WebhookDeliveries 3
  (Record/MarkDelivered/MarkFailed), ImportJobs 5 (Create/Start/UpdateProgress/
  Complete/Fail), ExportJobs 4 (Create/Start/Complete/Fail).
- Queries (12): List + GetById per aggregate. Validators: 37 (one per command/query).
- Controllers (6): 25 `/api` paths, 37 operations. Port 5017.
- System types: PAYMENT / MARKETPLACE / LOGISTICS / EINVOICE / BANK / SSO.
  System + webhook status: ACTIVE / INACTIVE. Delivery: PENDING / DELIVERED / FAILED.
  Jobs: PENDING / RUNNING / COMPLETED / FAILED.
- URL rule: BaseUrl (optional) and TargetUrl (required) must be valid absolute
  http(s) URLs — enforced in factory and validators.

## Slice 14 addendum — dispatcher/adapters/import-export (2026-12-20, NOT live-proven)

Prereqs: run the Slice 14 block in `sql/16_integration.sql` once;
re-seed permissions (97: +`integration.dispatch`,
`integration.importexport`) + re-login. **RabbitMQ:** consumer queues
changed shape (S-E12.1 retry/DLQ) — delete existing consumer queues
once before restarting services, or declare fails as inequivalent.
Poison flow: fail → `<queue>.retry` (30s TTL) → main, 5 retries →
`<queue>.dlq`. Replay = republish DLQ messages back to the main queue
(management UI / shovel); handlers are inbox-idempotent.

1. `GET /integration/api/ops/adapters` → 7 points, NOT_CONFIGURED note.
   Typed calls (e.g. POST `/integration/api/ops/adapters/payment/authorize`)
   answer NOT_CONFIGURED — no vendor frozen, nothing sent.
2. Register system (type IMPORT_EXPORT accepted) + webhook
   `PosSaleCompleted` → your test receiver. With dispatcher disabled
   (default): POST `/integration/api/ops/dispatch/run` → notConfigured
   count, receipt outcome NOT_CONFIGURED, delivery stays PENDING.
3. Set `Integration:WebhookSigningSecret` + `Integration:Dispatcher:Enabled=true`,
   dispatch again → receiver gets HMAC-signed versioned envelope
   (`X-Anaya-Signature: t=…,v1=…`); verify signature receiver-side.
   Point webhook at a 500 endpoint → RETRYING with backoff → after 5
   attempts DEAD_LETTER + WebhookDeliveryDeadLettered event; replay via
   POST `/integration/api/ops/deliveries/{id}/replay` (integration.dispatch).
4. Publish/raise a domain event → matching subscription gets a delivery
   (tenant-scoped; other tenant's subscription gets nothing); redelivery
   creates no duplicate.
5. Import dry-run: POST `/integration/api/ops/import/run`
   {entityType:"SKU", format:"CSV", content:"code,name,mrp\nSKU1,Soap,45\nSKU2,,30\n",
   dryRun:true} → 1 valid/1 invalid, 0 committed. Commit with
   COMMIT_VALID → 1 staged row + ImportRowsCommitted event;
   ALL_OR_NOTHING → 0 committed.
6. Export: POST `/integration/api/ops/export/run` → CSV content +
   contentHash + schedule nextRunAt.
7. Frontend `/app/integration`: health, adapters, systems, webhooks,
   failure queue replay, import/export centre (permission-gated).
