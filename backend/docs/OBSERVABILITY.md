# Observability (2027-01-02 GTM slice)

## Health endpoints

| Endpoint | Auth | Meaning |
|---|---|---|
| `GET /health` (Gateway + each service) | anonymous | Liveness: process is up. Says nothing downstream. |
| `GET /health/ready` (each service) | anonymous | Readiness: that service's DB check (Reporting: Mongo). |
| `GET /health/aggregate` (Gateway `:5000`) | anonymous = overall only; staff JWT = full detail | TCP reachability of Postgres/Redis/RabbitMQ/MongoDB + HTTP `/health` of all 17 services via YARP cluster addresses. Per-check `UP`/`DOWN`/`NOT_CONFIGURED` with latency; overall `UP`/`DEGRADED`/`DOWN`. Nothing reports UP without a real probe. |

Aggregate config (env `Health__*`): `Health:PostgresHost/Port` (5432),
`Health:RedisHost/Port` (6379), `Health:RabbitHost/Port` (5672),
`Health:MongoHost/Port` (27017), `Health:TimeoutMs` (2000). Defaults are
localhost standard ports — set hosts explicitly in Docker/production
(service DNS names). Note TCP-open ≠ protocol-healthy (e.g. Postgres
accepting connections but rejecting auth still probes UP here; the
per-service `/health/ready` DB check is the deeper signal).

Alerting: point any uptime checker at `/health/aggregate` and alert on
non-`UP` overall or HTTP failure. No metrics/alerting vendor is wired —
that is a provider freeze, not invented here.

## Correlation ids

`CorrelationIdMiddleware` (`Anaya.Shared.Security`): accepts inbound
`X-Correlation-Id` (8–128 chars, `[A-Za-z0-9._-]`), else generates one;
echoes it on the response, stores it in `HttpContext.Items`, and opens a
log scope so request logs carry it. Gateway forwards the header
downstream (YARP default).

Wired today: **Gateway + Identity**. Remaining services adopt with one
line after `var app = builder.Build();`:

```csharp
app.UseCorrelationId();   // using Anaya.Shared.Security; already referenced by every Api
```

Until then, downstream logs for other services correlate by timestamp +
tenant/user claims only — stated plainly, not claimed solved.

## Logging / metrics / tracing — current honest state

- Logs: ASP.NET Core console logging per service; no central aggregation,
  no structured sink configured. Production slice: ship stdout to the
  host's collector; keep correlation id in scope.
- Metrics: none exposed (no Prometheus/OpenTelemetry packages yet).
- Tracing: correlation id only; no distributed tracing spans.
- Crash/client diagnostics upload: not built (clients gap, tracked in
  the 2027-01-02 gap register).

Next ops slice candidates (need Babi's provider choices): log aggregation,
metrics + alert rules, uptime monitor, WAL/PITR backups.
