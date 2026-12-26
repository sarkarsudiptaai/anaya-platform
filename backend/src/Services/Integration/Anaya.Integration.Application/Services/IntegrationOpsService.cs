using System.Text.Json;
using Anaya.Integration.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Application.Services;

/// <summary>
/// Slice 14 operations (S-E15.1/.3/.4/.5): signed webhook dispatch with
/// retry/backoff/DLQ/receipts, event→subscription routing, import/export
/// pipeline execution, failure-queue replay and health summary.
/// Dispatcher is config-gated at the transport: disabled (default) =
/// NOT_CONFIGURED receipt, delivery stays due — nothing is sent and
/// nothing is silently marked delivered. Human approval rule: replay and
/// dispatch-now are operator actions behind integration.dispatch;
/// adapters that move money/stock stay NOT_CONFIGURED until a vendor
/// freeze, so no AI/automation can move money through here.
/// </summary>
public sealed class IntegrationOpsService
{
    public const int DefaultMaxAttempts = 5;

    private readonly IIntegrationDbContext _db;
    private readonly IWebhookTransport _transport;
    private readonly IWebhookSecretResolver _secrets;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public IntegrationOpsService(IIntegrationDbContext db,
        IWebhookTransport transport, IWebhookSecretResolver secrets,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _db = db; _transport = transport; _secrets = secrets;
        _outbox = outbox; _tenant = tenant;
    }

    // ---- S-E15.4 routing -------------------------------------------------
    /// <summary>Fan one domain event out to matching ACTIVE subscriptions
    /// of the same tenant. Idempotent per (webhook, sourceEventId).</summary>
    public async Task<int> RouteEventAsync(Guid tenantId, string eventType,
        string sourceEventId, string payload, CancellationToken ct = default)
    {
        var hooks = await _db.Webhooks.IgnoreQueryFilters()
            .Where(w => w.TenantId == tenantId && w.Status == Webhook.Active)
            .ToListAsync(ct);
        var created = 0;
        foreach (var hook in hooks.Where(h => h.MatchesEvent(eventType)))
        {
            var exists = await _db.WebhookDeliveries.IgnoreQueryFilters()
                .AnyAsync(d => d.WebhookId == hook.Id
                    && d.SourceEventId == sourceEventId, ct);
            if (exists) continue;
            var delivery = WebhookDelivery.CreateRouted(hook.Id, eventType,
                sourceEventId, WrapPayload(eventType, hook.PayloadVersion, payload),
                hook.PayloadVersion).Value!;
            delivery.TenantId = tenantId;
            _db.WebhookDeliveries.Add(delivery);
            created++;
        }
        if (created > 0) await _db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>Versioned envelope so receivers can pin a contract version.</summary>
    public static string WrapPayload(string eventType, int version, string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(
                string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            return JsonSerializer.Serialize(new
            {
                eventType,
                payloadVersion = version,
                data = doc.RootElement.Clone(),
            });
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(new
            {
                eventType, payloadVersion = version, data = payload,
            });
        }
    }

    // ---- S-E15.1 dispatch ------------------------------------------------
    public sealed record DispatchSummary(int Attempted, int Delivered,
        int Retrying, int DeadLettered, int NotConfigured);

    /// <summary>Dispatch all due deliveries (worker tick / operator run).</summary>
    public async Task<DispatchSummary> DispatchDueAsync(
        int maxAttempts = DefaultMaxAttempts, int batch = 50,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var due = await _db.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => (d.Status == WebhookDelivery.Pending
                    || d.Status == WebhookDelivery.Retrying)
                && (d.NextAttemptAt == null || d.NextAttemptAt <= now))
            .OrderBy(d => d.CreatedAt).Take(batch).ToListAsync(ct);
        int delivered = 0, retrying = 0, dead = 0, notConfigured = 0;
        foreach (var delivery in due)
        {
            var outcome = await DispatchOneAsync(delivery, maxAttempts, ct);
            switch (outcome)
            {
                case WebhookTransportResult.Delivered: delivered++; break;
                case WebhookTransportResult.NotConfigured: notConfigured++; break;
                default:
                    if (delivery.Status == WebhookDelivery.DeadLetter) dead++;
                    else retrying++;
                    break;
            }
        }
        return new DispatchSummary(due.Count, delivered, retrying, dead, notConfigured);
    }

    public async Task<string> DispatchOneAsync(WebhookDelivery delivery,
        int maxAttempts = DefaultMaxAttempts, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var hook = await _db.Webhooks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.Id == delivery.WebhookId, ct);
        if (hook is null)
        {
            delivery.RecordDispatchFailure("Webhook subscription no longer exists.",
                null, null, maxAttempts, now);
            AddReceipt(delivery, WebhookDeliveryAttempt.Failed, null,
                delivery.LastError, null, now);
            await _db.SaveChangesAsync(ct);
            return WebhookTransportResult.Failed;
        }

        // Signing secret: per-system config reference, resolved at send time.
        var secretRef = await _db.IntegrationConfigs.IgnoreQueryFilters()
            .Where(c => c.ExternalSystemId == hook.ExternalSystemId
                && c.ConfigKey == "webhook.signing.secret.ref")
            .Select(c => c.ConfigValue).FirstOrDefaultAsync(ct);
        var secret = _secrets.Resolve(secretRef);
        var signature = secret is null ? null
            : WebhookSigner.Sign(secret, now.ToUnixTimeSeconds(), delivery.Payload);
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json",
            [WebhookSigner.EventHeaderName] = delivery.EventType ?? "webhook",
            [WebhookSigner.DeliveryHeaderName] = delivery.Id.ToString(),
        };
        if (signature is not null) headers[WebhookSigner.HeaderName] = signature;

        var result = await _transport.SendAsync(hook.TargetUrl,
            delivery.Payload, headers, ct);

        if (result.Outcome == WebhookTransportResult.NotConfigured)
        {
            // Nothing sent: keep due, receipt says why, retry in an hour
            // (config change, not a target failure — no budget spent).
            AddReceipt(delivery, WebhookDeliveryAttempt.NotConfigured, null,
                result.Error, signature, now);
            await _db.SaveChangesAsync(ct);
            return WebhookTransportResult.NotConfigured;
        }
        if (result.Outcome == WebhookTransportResult.Delivered)
        {
            delivery.MarkDispatched(result.StatusCode ?? 200, signature);
            AddReceipt(delivery, WebhookDeliveryAttempt.Delivered,
                result.StatusCode, null, signature, now);
            await _db.SaveChangesAsync(ct);
            return WebhookTransportResult.Delivered;
        }
        delivery.RecordDispatchFailure(result.Error ?? "Dispatch failed.",
            result.StatusCode, signature, maxAttempts, now);
        AddReceipt(delivery, WebhookDeliveryAttempt.Failed,
            result.StatusCode, result.Error, signature, now);
        if (delivery.Status == WebhookDelivery.DeadLetter)
        {
            await _outbox.AddAsync("WebhookDelivery", delivery.Id,
                nameof(WebhookDeliveryDeadLettered),
                new WebhookDeliveryDeadLettered(delivery.TenantId, delivery.Id,
                    delivery.WebhookId, delivery.EventType, delivery.Attempts,
                    delivery.LastError, now), ct);
        }
        await _db.SaveChangesAsync(ct);
        return WebhookTransportResult.Failed;
    }

    private void AddReceipt(WebhookDelivery delivery, string outcome,
        int? statusCode, string? error, string? signature, DateTimeOffset now)
    {
        var receipt = WebhookDeliveryAttempt.Record(delivery.Id,
            outcome == WebhookDeliveryAttempt.NotConfigured ? delivery.Attempts + 1 : delivery.Attempts,
            outcome, statusCode, error, signature, now);
        receipt.TenantId = delivery.TenantId;
        _db.WebhookDeliveryAttempts.Add(receipt);
    }

    // ---- S-E15.5 replay / health ----------------------------------------
    public async Task<Result> ReplayAsync(Guid deliveryId, CancellationToken ct = default)
    {
        var delivery = await _db.WebhookDeliveries
            .FirstOrDefaultAsync(d => d.Id == deliveryId, ct);
        if (delivery is null)
            return Result.Failure(Errors.NotFound("Webhook delivery not found."));
        var replay = delivery.Replay();
        if (replay.IsFailure) return replay;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public sealed record HealthSummary(int ExternalSystems, int ActiveWebhooks,
        int Pending, int Retrying, int DeadLetter, int Delivered,
        int ImportJobs, int ExportJobs, string DispatcherNote);

    public async Task<HealthSummary> HealthAsync(CancellationToken ct = default)
    {
        var deliveries = _db.WebhookDeliveries;
        return new HealthSummary(
            await _db.ExternalSystems.CountAsync(ct),
            await _db.Webhooks.CountAsync(w => w.Status == Webhook.Active, ct),
            await deliveries.CountAsync(d => d.Status == WebhookDelivery.Pending, ct),
            await deliveries.CountAsync(d => d.Status == WebhookDelivery.Retrying, ct),
            await deliveries.CountAsync(d => d.Status == WebhookDelivery.DeadLetter, ct),
            await deliveries.CountAsync(d => d.Status == WebhookDelivery.Delivered, ct),
            await _db.ImportJobs.CountAsync(ct),
            await _db.ExportJobs.CountAsync(ct),
            "Dispatcher sends only when Integration:Dispatcher:Enabled=true " +
            "and a signing secret resolves; otherwise NOT_CONFIGURED receipts.");
    }

    // ---- S-E15.3 import / export ----------------------------------------
    public sealed record ImportRunResult(Guid JobId, string EntityType,
        int Total, int Valid, int Invalid, int Committed, bool DryRun,
        IReadOnlyList<object> Errors);

    public async Task<Result<ImportRunResult>> RunImportAsync(string entityType,
        string format, string content,
        IReadOnlyDictionary<string, string>? mapping, string commitPolicy,
        bool dryRun, string source, CancellationToken ct = default)
    {
        IReadOnlyList<Dictionary<string, string>> rows;
        try { rows = ImportExportPipeline.ParseRows(format, content); }
        catch (Exception ex)
        {
            return Result<ImportRunResult>.Failure(
                Errors.Validation($"Could not parse {format} content: {ex.Message}"));
        }
        var report = ImportExportPipeline.Validate(entityType, rows, mapping);
        var committable = ImportExportPipeline.CommittableCount(
            report, commitPolicy, dryRun);

        var job = ImportJob.Create(source, report.EntityType, report.Total).Value!;
        job.TenantId = _tenant.TenantId;
        var configured = job.ConfigurePipeline(
            mapping is null ? null : JsonSerializer.Serialize(mapping),
            commitPolicy, dryRun);
        if (configured.IsFailure)
            return Result<ImportRunResult>.Failure(configured.Error!);
        _db.ImportJobs.Add(job);

        var committed = 0;
        foreach (var row in report.Rows)
        {
            var status = !row.Valid ? ImportJobRow.Rejected
                : dryRun ? ImportJobRow.DryRunValid
                : committable > 0 ? ImportJobRow.Committed
                : ImportJobRow.Rejected;
            if (status == ImportJobRow.Committed) committed++;
            var staged = ImportJobRow.Create(job.Id, row.RowNumber,
                JsonSerializer.Serialize(row.Mapped), status,
                row.Error ?? (status == ImportJobRow.Rejected && row.Valid
                    ? "Held by ALL_OR_NOTHING policy: file contains invalid rows."
                    : null));
            staged.TenantId = _tenant.TenantId;
            _db.ImportJobRows.Add(staged);
        }
        var errors = report.Rows.Where(r => !r.Valid)
            .Select(r => (object)new { row = r.RowNumber, error = r.Error })
            .ToList();
        job.RecordValidation(report.Total, report.Valid, report.Invalid,
            committed, JsonSerializer.Serialize(new
            {
                report.EntityType, report.Total, report.Valid, report.Invalid,
                committed, dryRun, errors,
            }));
        if (committed > 0)
        {
            await _outbox.AddAsync("ImportJob", job.Id,
                nameof(ImportRowsCommitted),
                new ImportRowsCommitted(_tenant.TenantId, job.Id,
                    report.EntityType, committed, report.Invalid,
                    DateTimeOffset.UtcNow), ct);
            var applyRows = report.Rows.Where(r => r.Valid)
                .Select(r => new { rowNumber = r.RowNumber, fields = r.Mapped })
                .ToList();
            await _outbox.AddAsync("ImportJob", job.Id,
                nameof(ImportRowsApplyRequested),
                new ImportRowsApplyRequested(_tenant.TenantId, job.Id,
                    report.EntityType, JsonSerializer.Serialize(applyRows),
                    DateTimeOffset.UtcNow), ct);
        }
        await _db.SaveChangesAsync(ct);
        return Result<ImportRunResult>.Success(new ImportRunResult(job.Id,
            report.EntityType, report.Total, report.Valid, report.Invalid,
            committed, dryRun, errors));
    }

    /// <summary>Slice A: apply a prior dry-run job — DRY_RUN_VALID rows
    /// become COMMITTED and the owning service is asked to apply them.
    /// Idempotent: a job with no dry-run rows left is a conflict.</summary>
    public async Task<Result<ImportRunResult>> ApplyImportJobAsync(
        Guid jobId, CancellationToken ct = default)
    {
        var job = await _db.ImportJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null)
            return Result<ImportRunResult>.Failure(Errors.NotFound("Import job"));
        var rows = await _db.ImportJobRows
            .Where(r => r.ImportJobId == jobId
                && r.Status == ImportJobRow.DryRunValid)
            .OrderBy(r => r.RowNumber).ToListAsync(ct);
        if (rows.Count == 0)
            return Result<ImportRunResult>.Failure(Errors.Conflict(
                "No DRY_RUN_VALID rows to apply (already applied or not a dry run)."));
        foreach (var row in rows) row.MarkCommitted();
        var applyRows = rows.Select(r => new
        {
            rowNumber = r.RowNumber,
            fields = JsonSerializer.Deserialize<Dictionary<string, string>>(r.RowJson)
                ?? new Dictionary<string, string>(),
        }).ToList();
        await _outbox.AddAsync("ImportJob", job.Id,
            nameof(ImportRowsApplyRequested),
            new ImportRowsApplyRequested(_tenant.TenantId, job.Id,
                job.EntityType, JsonSerializer.Serialize(applyRows),
                DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<ImportRunResult>.Success(new ImportRunResult(job.Id,
            job.EntityType, rows.Count, rows.Count, 0, rows.Count, false,
            new List<object>()));
    }

    /// <summary>Slice A: record the owning service's per-row outcome.</summary>
    public async Task<Result> RecordImportAppliedAsync(
        ImportRowsApplied evt, CancellationToken ct = default)
    {
        var failures = new Dictionary<int, string>();
        try
        {
            using var doc = JsonDocument.Parse(evt.FailuresJson);
            foreach (var el in doc.RootElement.EnumerateArray())
                failures[el.GetProperty("rowNumber").GetInt32()] =
                    el.TryGetProperty("error", out var e)
                        ? e.GetString() ?? "apply failed" : "apply failed";
        }
        catch (JsonException) { /* failures stay COMMITTED, visible */ }
        var rows = await _db.ImportJobRows.IgnoreQueryFilters()
            .Where(r => r.ImportJobId == evt.ImportJobId
                && r.TenantId == evt.TenantId
                && r.Status == ImportJobRow.Committed)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            if (failures.TryGetValue(row.RowNumber, out var error))
                row.MarkApplyFailed(error);
            else
                row.MarkApplied();
        }
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public sealed record ExportRunResult(Guid JobId, string EntityType,
        string Format, int RowCount, string ContentHash, string Content,
        DateTimeOffset? NextRunAt);

    public async Task<Result<ExportRunResult>> RunExportAsync(string entityType,
        string format, IReadOnlyList<Dictionary<string, string>> rows,
        string? schedule, CancellationToken ct = default)
    {
        var fmt = (format ?? "CSV").Trim().ToUpperInvariant();
        var content = fmt == "JSON"
            ? JsonSerializer.Serialize(rows)
            : ImportExportPipeline.ToCsv(
                rows.Select(r => (IReadOnlyDictionary<string, string>)r).ToList());
        var hash = ImportExportPipeline.ContentHash(content);
        var now = DateTimeOffset.UtcNow;
        var job = ExportJob.Create(entityType).Value!;
        job.TenantId = _tenant.TenantId;
        var next = ExportJob.NextRunFor(schedule, now);
        var recorded = job.RecordGenerated(fmt, rows.Count, hash,
            $"integration-export://{job.Id:N}.{fmt.ToLowerInvariant()}",
            schedule, next);
        if (recorded.IsFailure)
            return Result<ExportRunResult>.Failure(recorded.Error!);
        _db.ExportJobs.Add(job);
        await _outbox.AddAsync("ExportJob", job.Id, nameof(ExportGenerated),
            new ExportGenerated(_tenant.TenantId, job.Id, entityType, fmt,
                rows.Count, hash, now), ct);
        await _db.SaveChangesAsync(ct);
        return Result<ExportRunResult>.Success(new ExportRunResult(job.Id,
            entityType, fmt, rows.Count, hash, content, next));
    }
}
