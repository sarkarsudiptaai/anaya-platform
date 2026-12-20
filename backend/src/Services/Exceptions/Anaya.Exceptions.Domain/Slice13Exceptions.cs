using System.Security.Cryptography;
using System.Text;
using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

// Slice 13 (E14.5–E14.8) — DETERMINISTIC detection + human-gated execution.
// AI direction (Babi, 2026-12-20, verbatim): "Deterministic engines only,
// Python AI later" was superseded the same day by: "We will not use python
// rathen we will create small agents with AI models using c#" and "We will
// create home grown frugal ai (SLMs)". So: no Python, no big external LLM
// API as the default; the future layer is home-grown frugal AI — small
// language models (SLMs) built/run in-house with C#/.NET agents around
// them. No model is built, trained or called in this slice. Detection here
// is explicit rules with thresholds; a future C# SLM agent is only another
// API caller submitting recommendations (SourceKind = CSHARP_SLM_AGENT),
// and human approval remains non-negotiable before any stock/price/
// payment/finance change executes.

/// <summary>Where a recommendation came from. Future C# SLM agents submit
/// through the same API and the same human gate as deterministic rules.</summary>
public static class RecommendationSource
{
    public const string DeterministicRule = "DETERMINISTIC_RULE";
    public const string CSharpSlmAgent = "CSHARP_SLM_AGENT"; // future, not built in Slice 13
    public const string Human = "HUMAN";
}

/// <summary>
/// C# agent seam (interface only, S-E14.5/E14.6): a future home-grown SLM
/// agent implements this in C# and submits proposals; it can never execute.
/// No implementation ships in Slice 13 and no model is called.
/// </summary>
public interface IAgentRecommendationSource
{
    string SourceKind { get; }
    Task<IReadOnlyList<AgentProposal>> ProposeAsync(CancellationToken ct = default);
}

public sealed record AgentProposal(string RecommendationType, Guid EntityId,
    string PayloadJson, string Explain);

/// <summary>Configurable deterministic detection rule (S-E14.5).</summary>
public sealed class DetectionRule : IAuditable
{
    public const string AdjustmentValue = "ADJUSTMENT_VALUE";
    public const string PriceChangePct = "PRICE_CHANGE_PCT";
    public const string VoidCount = "VOID_COUNT";
    public const string VoidValue = "VOID_VALUE";
    public const string CashVariance = "CASH_VARIANCE";
    public const string MatchExceptionValue = "MATCH_EXCEPTION_VALUE";
    public const string ForecastErrorWape = "FORECAST_ERROR_WAPE";
    public const string DiscountPct = "DISCOUNT_PCT";
    public const string RefundValue = "REFUND_VALUE";
    public const string ShrinkagePct = "SHRINKAGE_PCT";

    public static readonly string[] Kinds =
    {
        AdjustmentValue, PriceChangePct, VoidCount, VoidValue, CashVariance,
        MatchExceptionValue, ForecastErrorWape, DiscountPct, RefundValue, ShrinkagePct,
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Kind { get; private set; } = string.Empty;
    public decimal Threshold { get; private set; }
    public string BaseSeverity { get; private set; } = AnomalyEvent.Medium;
    public int SlaHours { get; private set; } = 24;
    public Guid? RouteToUserId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private DetectionRule() { }

    public static Result<DetectionRule> Create(string code, string kind, decimal threshold,
        string baseSeverity, int slaHours, Guid? routeToUserId)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Result<DetectionRule>.Failure(Errors.Validation("Code is required."));
        if (!Kinds.Contains(kind))
            return Result<DetectionRule>.Failure(Errors.Validation(
                $"Kind must be one of: {string.Join(", ", Kinds)}."));
        if (threshold < 0)
            return Result<DetectionRule>.Failure(Errors.Validation("Threshold cannot be negative."));
        if (baseSeverity is not (AnomalyEvent.Low or AnomalyEvent.Medium
            or AnomalyEvent.High or AnomalyEvent.Critical))
            return Result<DetectionRule>.Failure(Errors.Validation(
                "BaseSeverity must be LOW, MEDIUM, HIGH or CRITICAL."));
        if (slaHours is < 1 or > 720)
            return Result<DetectionRule>.Failure(Errors.Validation("SlaHours must be 1..720."));
        return Result<DetectionRule>.Success(new DetectionRule
        {
            Id = Guid.NewGuid(), Code = code.Trim().ToUpperInvariant(), Kind = kind,
            Threshold = threshold, BaseSeverity = baseSeverity, SlaHours = slaHours,
            RouteToUserId = routeToUserId,
        });
    }

    public Result Update(decimal threshold, string baseSeverity, int slaHours,
        Guid? routeToUserId, bool isActive)
    {
        if (threshold < 0 || slaHours is < 1 or > 720)
            return Result.Failure(Errors.Validation("Threshold >= 0 and SlaHours 1..720 required."));
        Threshold = threshold; BaseSeverity = baseSeverity; SlaHours = slaHours;
        RouteToUserId = routeToUserId; IsActive = isActive;
        return Result.Success();
    }
}

/// <summary>One observed fact fed to the detection engine (from a consumer
/// event or the evaluate API). Value is compared to the rule threshold.</summary>
public sealed record DetectionObservation(string Kind, string EntityType, Guid EntityId,
    decimal Value, string Detail);

public sealed record DetectionHit(DetectionRule Rule, DetectionObservation Observation,
    string Severity, string CorrelationKey, string Explain);

/// <summary>
/// Deterministic detection: |value| strictly above threshold hits; severity
/// escalates one step per doubling of the threshold (capped CRITICAL).
/// Same rule + same observation always produce the same hit.
/// </summary>
public static class DetectionEngine
{
    private static readonly string[] Ladder =
        { AnomalyEvent.Low, AnomalyEvent.Medium, AnomalyEvent.High, AnomalyEvent.Critical };

    public static IReadOnlyList<DetectionHit> Evaluate(
        IReadOnlyList<DetectionRule> rules, IReadOnlyList<DetectionObservation> observations,
        DateOnly businessDate)
    {
        var hits = new List<DetectionHit>();
        foreach (var obs in observations)
        foreach (var rule in rules.Where(r => r.IsActive && r.Kind == obs.Kind))
        {
            var magnitude = Math.Abs(obs.Value);
            if (magnitude <= rule.Threshold) continue;
            var doublings = rule.Threshold <= 0 ? 3
                : (int)Math.Floor(Math.Log2((double)(magnitude / rule.Threshold)));
            var idx = Math.Min(Ladder.Length - 1,
                Array.IndexOf(Ladder, rule.BaseSeverity) + Math.Max(0, doublings));
            var severity = Ladder[idx];
            // Duplicate correlation: same rule + entity + business day = one case.
            var correlation = $"{rule.Code}:{obs.EntityType}:{obs.EntityId:N}:{businessDate:yyyyMMdd}";
            hits.Add(new DetectionHit(rule, obs, severity, correlation,
                $"{rule.Kind} |{obs.Value}| > threshold {rule.Threshold} " +
                $"({(rule.Threshold == 0 ? "∞" : (magnitude / rule.Threshold).ToString("0.00"))}×) " +
                $"→ {severity}. {obs.Detail}"));
        }
        return hits;
    }
}

/// <summary>Case SLA + escalation + auto-close policy (S-E14.8), pure rules.</summary>
public static class CaseSlaEngine
{
    public static DateTimeOffset DueAt(DateTimeOffset openedAt, int slaHours) =>
        openedAt.AddHours(slaHours);

    /// <summary>0 = within SLA, 1 = breached, 2 = breached by ≥1 SLA window,
    /// 3 = breached by ≥2 windows. Resolved/closed cases never escalate.</summary>
    public static int EscalationLevel(string status, DateTimeOffset openedAt,
        DateTimeOffset? slaDueAt, DateTimeOffset now)
    {
        if (status is ExceptionCase.Resolved or ExceptionCase.Closed) return 0;
        if (slaDueAt is null || now <= slaDueAt.Value) return 0;
        var window = slaDueAt.Value - openedAt;
        if (window <= TimeSpan.Zero) return 1;
        var overdueWindows = (now - slaDueAt.Value) / window;
        return overdueWindows >= 2 ? 3 : overdueWindows >= 1 ? 2 : 1;
    }

    /// <summary>Auto-close only a RESOLVED case idle past the policy window;
    /// never an open/investigating case, never silently.</summary>
    public static bool ShouldAutoClose(string status, DateTimeOffset resolvedOrUpdatedAt,
        DateTimeOffset now, int autoCloseAfterDays) =>
        status == ExceptionCase.Resolved && autoCloseAfterDays > 0
        && now >= resolvedOrUpdatedAt.AddDays(autoCloseAfterDays);
}

/// <summary>
/// Human-gated recommendation execution (S-E14.6). Lifecycle:
/// PROPOSED → APPROVED → EXECUTED → ROLLED_BACK, or PROPOSED → REJECTED.
/// The approver can never be the proposer (maker-checker). Execution does
/// not mutate another service directly: it records before/after and emits
/// an outbox instruction the owning service applies (price/stock/payment/
/// finance) — the rollback instruction carries the before-image. An
/// unapproved recommendation can never execute; there is no auto path.
/// </summary>
public sealed class RecommendationExecution : IAuditable
{
    public const string Proposed = "PROPOSED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Executed = "EXECUTED";
    public const string RolledBack = "ROLLED_BACK";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? RecommendationId { get; private set; }
    public string RecommendationType { get; private set; } = string.Empty; // STOCK/PRICE/PAYMENT/FINANCE
    public Guid EntityId { get; private set; }
    public string SourceKind { get; private set; } = RecommendationSource.DeterministicRule;
    public string BeforeJson { get; private set; } = "{}";
    public string AfterJson { get; private set; } = "{}";
    public string Explain { get; private set; } = string.Empty;
    public string Status { get; private set; } = Proposed;
    public Guid ProposedBy { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ExecutedAt { get; private set; }
    public DateTimeOffset? RolledBackAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private RecommendationExecution() { }

    public static Result<RecommendationExecution> Propose(Guid? recommendationId,
        string type, Guid entityId, string sourceKind, string beforeJson,
        string afterJson, string explain, Guid proposedBy)
    {
        if (type is not (AiRecommendation.Stock or AiRecommendation.Price
            or AiRecommendation.Payment or AiRecommendation.Finance))
            return Result<RecommendationExecution>.Failure(Errors.Validation(
                "Type must be STOCK, PRICE, PAYMENT or FINANCE."));
        if (entityId == Guid.Empty || proposedBy == Guid.Empty)
            return Result<RecommendationExecution>.Failure(Errors.Validation(
                "EntityId and proposer are required."));
        if (sourceKind is not (RecommendationSource.DeterministicRule
            or RecommendationSource.CSharpSlmAgent or RecommendationSource.Human))
            return Result<RecommendationExecution>.Failure(Errors.Validation(
                "SourceKind must be DETERMINISTIC_RULE, CSHARP_SLM_AGENT or HUMAN."));
        if (string.IsNullOrWhiteSpace(beforeJson) || string.IsNullOrWhiteSpace(afterJson)
            || beforeJson.Trim() == afterJson.Trim())
            return Result<RecommendationExecution>.Failure(Errors.Validation(
                "Before and after images are required and must differ (rollback needs the before-image)."));
        return Result<RecommendationExecution>.Success(new RecommendationExecution
        {
            Id = Guid.NewGuid(), RecommendationId = recommendationId,
            RecommendationType = type, EntityId = entityId, SourceKind = sourceKind,
            BeforeJson = beforeJson, AfterJson = afterJson,
            Explain = explain ?? string.Empty, ProposedBy = proposedBy,
        });
    }

    public Result Approve(Guid approver)
    {
        if (Status != Proposed)
            return Result.Failure(Errors.Validation("Only a PROPOSED execution can be approved."));
        if (approver == Guid.Empty || approver == ProposedBy)
            return Result.Failure(Errors.Validation(
                "Maker-checker: the approver cannot be the proposer."));
        Status = Approved; ApprovedBy = approver;
        return Result.Success();
    }

    public Result Reject(Guid approver)
    {
        if (Status != Proposed)
            return Result.Failure(Errors.Validation("Only a PROPOSED execution can be rejected."));
        if (approver == Guid.Empty || approver == ProposedBy)
            return Result.Failure(Errors.Validation(
                "Maker-checker: the rejecter cannot be the proposer."));
        Status = Rejected; ApprovedBy = approver;
        return Result.Success();
    }

    public Result Execute()
    {
        if (Status != Approved)
            return Result.Failure(Errors.Validation(
                "Human gate: only an APPROVED recommendation can execute. No auto-execution path exists."));
        Status = Executed; ExecutedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result Rollback()
    {
        if (Status != Executed)
            return Result.Failure(Errors.Validation("Only an EXECUTED recommendation can roll back."));
        Status = RolledBack; RolledBackAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}

/// <summary>
/// Platform audit pipeline tamper-evidence (S-E14.7): each ingested audit
/// row chains SHA-256(prevHash ‖ canonical row). Verification recomputes
/// the chain; any edited/deleted row breaks every later hash. Retention is
/// a stated policy value, not silent deletion.
/// </summary>
public static class AuditChainEngine
{
    public const string Genesis = "GENESIS";

    public static string Hash(string prevHash, Guid tenantId, Guid actorId, string action,
        string entityType, Guid entityId, string? beforeJson, string? afterJson,
        DateTimeOffset occurredAt)
    {
        var canonical = string.Join("|", prevHash, tenantId.ToString("N"),
            actorId.ToString("N"), action, entityType, entityId.ToString("N"),
            beforeJson ?? "", afterJson ?? "",
            occurredAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    public sealed record ChainRow(string PrevHash, string Hash, Guid TenantId, Guid ActorId,
        string Action, string EntityType, Guid EntityId, string? BeforeJson,
        string? AfterJson, DateTimeOffset OccurredAt);

    /// <summary>Returns the index of the first broken row, or -1 if intact.</summary>
    public static int Verify(IReadOnlyList<ChainRow> rows)
    {
        var prev = Genesis;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.PrevHash != prev) return i;
            var expected = Hash(r.PrevHash, r.TenantId, r.ActorId, r.Action,
                r.EntityType, r.EntityId, r.BeforeJson, r.AfterJson, r.OccurredAt);
            if (expected != r.Hash) return i;
            prev = r.Hash;
        }
        return -1;
    }
}

/// <summary>Append-only chained audit row ingested from any service (S-E14.7).</summary>
public sealed class AuditChainEntry : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public long Sequence { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string? BeforeJson { get; private set; }
    public string? AfterJson { get; private set; }
    public string PrevHash { get; private set; } = AuditChainEngine.Genesis;
    public string Hash { get; private set; } = string.Empty;
    public string SourceService { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    private AuditChainEntry() { }

    public static AuditChainEntry Append(long sequence, string prevHash, Guid tenantId,
        Guid actorId, string action, string entityType, Guid entityId,
        string? beforeJson, string? afterJson, string sourceService, DateTimeOffset occurredAt) =>
        new()
        {
            Id = Guid.NewGuid(), Sequence = sequence, PrevHash = prevHash,
            TenantId = tenantId, ActorId = actorId, Action = action,
            EntityType = entityType, EntityId = entityId, BeforeJson = beforeJson,
            AfterJson = afterJson, SourceService = sourceService, OccurredAt = occurredAt,
            Hash = AuditChainEngine.Hash(prevHash, tenantId, actorId, action, entityType,
                entityId, beforeJson, afterJson, occurredAt),
        };
}
