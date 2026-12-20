using System.Text.Json;
using Anaya.Exceptions.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Exceptions.Application.Engines;

// Slice 13 (S-E14.5–S-E14.8): deterministic detection rules → anomaly +
// human case (deduplicated by correlation key), SLA escalation/auto-close
// sweep, human-gated executions with before/after + rollback instruction,
// hash-chained audit ingest. Future home-grown C# SLM agents submit
// proposals through the same propose endpoint (SourceKind CSHARP_SLM_AGENT)
// and the same maker-checker gate; no model is called here.

public sealed record DetectionRuleRequest(string Code, string Kind, decimal Threshold,
    string BaseSeverity, int SlaHours, Guid? RouteToUserId);
public sealed record EvaluateRequest(DateOnly BusinessDate,
    IReadOnlyList<DetectionObservation> Observations);
public sealed record ProposeExecutionRequest(Guid? RecommendationId, string Type,
    Guid EntityId, string SourceKind, string BeforeJson, string AfterJson, string Explain);
public sealed record AuditIngestRequest(Guid ActorId, string Action, string EntityType,
    Guid EntityId, string? BeforeJson, string? AfterJson, string SourceService,
    DateTimeOffset OccurredAt);

public sealed class ExceptionsEnginesService
{
    private readonly IExceptionsDbContext _db;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ExceptionsEnginesService(IExceptionsDbContext db, IOutboxWriter outbox,
        ITenantProvider tenant)
    { _db = db; _outbox = outbox; _tenant = tenant; }

    public async Task<Result<object>> UpsertRuleAsync(DetectionRuleRequest r, CancellationToken ct)
    {
        var existing = await _db.DetectionRules
            .FirstOrDefaultAsync(x => x.Code == r.Code.Trim().ToUpperInvariant(), ct);
        if (existing is null)
        {
            var created = DetectionRule.Create(r.Code, r.Kind, r.Threshold, r.BaseSeverity,
                r.SlaHours, r.RouteToUserId);
            if (created.IsFailure) return Result<object>.Failure(created.Error!);
            _db.DetectionRules.Add(created.Value!);
            await _db.SaveChangesAsync(ct);
            return Result<object>.Success(RuleView(created.Value!));
        }
        var updated = existing.Update(r.Threshold, r.BaseSeverity, r.SlaHours,
            r.RouteToUserId, true);
        if (updated.IsFailure) return Result<object>.Failure(updated.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(RuleView(existing));
    }

    public async Task<IReadOnlyList<object>> ListRulesAsync(CancellationToken ct) =>
        (await _db.DetectionRules.OrderBy(x => x.Code).ToListAsync(ct))
        .Select(x => (object)RuleView(x)).ToList();

    private static object RuleView(DetectionRule r) => new
    {
        r.Id, r.Code, r.Kind, r.Threshold, r.BaseSeverity, r.SlaHours,
        r.RouteToUserId, r.IsActive,
    };

    /// <summary>Deterministic evaluation: hits open anomaly + case once per
    /// correlation key (rule+entity+business day); repeats correlate.</summary>
    public async Task<Result<object>> EvaluateAsync(EvaluateRequest r, CancellationToken ct)
    {
        var rules = await _db.DetectionRules.Where(x => x.IsActive).ToListAsync(ct);
        var hits = DetectionEngine.Evaluate(rules, r.Observations, r.BusinessDate);
        var opened = new List<object>();
        var correlated = 0;
        foreach (var hit in hits)
        {
            var existingCase = await _db.ExceptionCases
                .FirstOrDefaultAsync(x => x.CorrelationKey == hit.CorrelationKey, ct);
            if (existingCase is not null) { correlated++; continue; }

            var anomaly = AnomalyEvent.Create(hit.Rule.Code, hit.Observation.EntityType,
                hit.Observation.EntityId, hit.Severity,
                JsonSerializer.Serialize(new
                {
                    hit.Observation.Kind, hit.Observation.Value, hit.Explain,
                    hit.CorrelationKey,
                }));
            if (anomaly.IsFailure) return Result<object>.Failure(anomaly.Error!);
            _db.AnomalyEvents.Add(anomaly.Value!);

            var caseNumber = $"DET-{hit.CorrelationKey.GetHashCode():X8}"[..12]
                + $"-{r.BusinessDate:yyyyMMdd}";
            var created = ExceptionCase.Create(caseNumber, "DETECTION_RULE",
                anomaly.Value!.Id,
                $"{hit.Rule.Kind} breach: {hit.Explain}"[..Math.Min(256,
                    $"{hit.Rule.Kind} breach: {hit.Explain}".Length)],
                hit.Rule.RouteToUserId);
            if (created.IsFailure) return Result<object>.Failure(created.Error!);
            var exceptionCase = created.Value!;
            exceptionCase.SetDetection(hit.Severity, hit.Rule.Code, hit.CorrelationKey,
                CaseSlaEngine.DueAt(DateTimeOffset.UtcNow, hit.Rule.SlaHours));
            _db.ExceptionCases.Add(exceptionCase);
            await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
                nameof(ExceptionCaseOpened),
                new ExceptionCaseOpened(_tenant.TenantId, exceptionCase.Id,
                    exceptionCase.CaseNumber, exceptionCase.SourceType,
                    exceptionCase.SourceId, DateTimeOffset.UtcNow), ct);
            opened.Add(new
            {
                caseId = exceptionCase.Id, exceptionCase.CaseNumber, hit.Severity,
                rule = hit.Rule.Code, explain = hit.Explain,
                slaDueAt = exceptionCase.SlaDueAt,
            });
        }
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new
        { hits = hits.Count, opened, correlatedDuplicates = correlated });
    }

    /// <summary>SLA sweep: escalate breached cases, auto-close idle resolved
    /// cases per policy. Explicit run, never a silent background mutation
    /// without a record (escalation level is stored on the case).</summary>
    public async Task<object> SlaSweepAsync(int autoCloseAfterDays, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var cases = await _db.ExceptionCases
            .Where(x => x.Status != ExceptionCase.Closed).ToListAsync(ct);
        var escalated = 0; var autoClosed = 0;
        foreach (var c in cases)
        {
            var level = CaseSlaEngine.EscalationLevel(c.Status, c.OpenedAt, c.SlaDueAt, now);
            if (level != c.EscalationLevel) { c.SetEscalation(level); escalated++; }
            if (CaseSlaEngine.ShouldAutoClose(c.Status, c.ResolvedAt ?? c.UpdatedAt, now,
                    autoCloseAfterDays))
            {
                if (c.Close().IsSuccess) autoClosed++;
            }
        }
        await _db.SaveChangesAsync(ct);
        return new { scanned = cases.Count, escalated, autoClosed };
    }

    public async Task<Result<object>> ProposeAsync(ProposeExecutionRequest r, Guid actor,
        CancellationToken ct)
    {
        var created = RecommendationExecution.Propose(r.RecommendationId, r.Type, r.EntityId,
            r.SourceKind, r.BeforeJson, r.AfterJson, r.Explain, actor);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        _db.RecommendationExecutions.Add(created.Value!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(ExecutionView(created.Value!));
    }

    public async Task<Result<object>> DecideAsync(Guid id, bool approve, Guid actor,
        CancellationToken ct)
    {
        var execution = await _db.RecommendationExecutions
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (execution is null)
            return Result<object>.Failure(Errors.NotFound("Recommendation execution"));
        var result = approve ? execution.Approve(actor) : execution.Reject(actor);
        if (result.IsFailure) return Result<object>.Failure(result.Error!);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(ExecutionView(execution));
    }

    /// <summary>Execute an APPROVED recommendation: records execution and
    /// emits the owning-service instruction (after-image). Rollback emits
    /// the before-image instruction. Exceptions never mutates stock/price/
    /// payment/finance directly.</summary>
    public async Task<Result<object>> ExecuteAsync(Guid id, bool rollback, CancellationToken ct)
    {
        var execution = await _db.RecommendationExecutions
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (execution is null)
            return Result<object>.Failure(Errors.NotFound("Recommendation execution"));
        var result = rollback ? execution.Rollback() : execution.Execute();
        if (result.IsFailure) return Result<object>.Failure(result.Error!);
        await _outbox.AddAsync("RecommendationExecution", execution.Id,
            rollback ? "RecommendationRollbackInstructed" : "RecommendationExecutionInstructed",
            new
            {
                TenantId = _tenant.TenantId, ExecutionId = execution.Id,
                execution.RecommendationType, execution.EntityId,
                ImageJson = rollback ? execution.BeforeJson : execution.AfterJson,
                OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(ExecutionView(execution));
    }

    public async Task<IReadOnlyList<object>> ListExecutionsAsync(string? status,
        CancellationToken ct) =>
        (await _db.RecommendationExecutions
            .Where(x => status == null || x.Status == status)
            .OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct))
        .Select(x => (object)ExecutionView(x)).ToList();

    private static object ExecutionView(RecommendationExecution e) => new
    {
        e.Id, e.RecommendationId, e.RecommendationType, e.EntityId, e.SourceKind,
        e.BeforeJson, e.AfterJson, e.Explain, e.Status, e.ProposedBy, e.ApprovedBy,
        e.ExecutedAt, e.RolledBackAt,
    };

    /// <summary>Hash-chained audit ingest (S-E14.7), append-only.</summary>
    public async Task<Result<object>> IngestAuditAsync(AuditIngestRequest r, CancellationToken ct)
    {
        if (r.ActorId == Guid.Empty || string.IsNullOrWhiteSpace(r.Action)
            || string.IsNullOrWhiteSpace(r.EntityType) || r.EntityId == Guid.Empty)
            return Result<object>.Failure(Errors.Validation(
                "ActorId, Action, EntityType and EntityId are required."));
        var last = await _db.AuditChainEntries
            .OrderByDescending(x => x.Sequence).FirstOrDefaultAsync(ct);
        var entry = AuditChainEntry.Append((last?.Sequence ?? 0) + 1,
            last?.Hash ?? AuditChainEngine.Genesis, _tenant.TenantId, r.ActorId, r.Action,
            r.EntityType, r.EntityId, r.BeforeJson, r.AfterJson, r.SourceService, r.OccurredAt);
        _db.AuditChainEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        return Result<object>.Success(new { entry.Id, entry.Sequence, entry.Hash });
    }

    public async Task<object> VerifyAuditChainAsync(CancellationToken ct)
    {
        var rows = await _db.AuditChainEntries.OrderBy(x => x.Sequence).ToListAsync(ct);
        var broken = AuditChainEngine.Verify(rows.Select(x =>
            new AuditChainEngine.ChainRow(x.PrevHash, x.Hash, x.TenantId, x.ActorId,
                x.Action, x.EntityType, x.EntityId, x.BeforeJson, x.AfterJson,
                x.OccurredAt)).ToList());
        return new { entries = rows.Count, intact = broken < 0, firstBrokenIndex = broken };
    }

    /// <summary>Single approvals inbox (S-E11.12 backend): proposed
    /// executions + open cases by severity/SLA in one view.</summary>
    public async Task<object> ApprovalsInboxAsync(CancellationToken ct)
    {
        var proposed = await _db.RecommendationExecutions
            .Where(x => x.Status == RecommendationExecution.Proposed)
            .OrderBy(x => x.CreatedAt).Take(200).ToListAsync(ct);
        var openCases = await _db.ExceptionCases
            .Where(x => x.Status == ExceptionCase.Open
                || x.Status == ExceptionCase.Investigating)
            .OrderBy(x => x.SlaDueAt).Take(200).ToListAsync(ct);
        return new
        {
            pendingApprovals = proposed.Select(ExecutionView).ToList(),
            openCases = openCases.Select(c => new
            {
                c.Id, c.CaseNumber, c.Title, c.Status, c.Severity, c.RuleCode,
                c.AssignedTo, c.SlaDueAt, c.EscalationLevel,
            }).ToList(),
        };
    }
}
