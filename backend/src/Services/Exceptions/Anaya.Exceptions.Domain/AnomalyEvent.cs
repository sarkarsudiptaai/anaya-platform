using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// A detected anomaly, one per rule hit (rules A01–A09: sales spike/drop,
/// POS void/discount abuse, refund fraud, inventory discrepancy/shrinkage,
/// invoice vs PO/GRN mismatch, margin-breaking price change, payment
/// failure/duplicate, loyalty abuse, SLA meta-rule). This service records
/// detected anomalies; it does not invent how detection works — the rule
/// code is a string the detector supplies, and the payload is the
/// detector's JSON document (the Domain never parses JSON). Once raised an
/// anomaly is never edited, only moved through its lifecycle: OPEN →
/// INVESTIGATING → RESOLVED, or OPEN/INVESTIGATING → DISMISSED. Resolving
/// or dismissing directly from OPEN is allowed — investigation is a working
/// state, not a gate; a false positive seen by a person is dismissed
/// without a round trip through INVESTIGATING.
/// </summary>
public sealed class AnomalyEvent : IAuditable
{
    public const string Low = "LOW";
    public const string Medium = "MEDIUM";
    public const string High = "HIGH";
    public const string Critical = "CRITICAL";

    public const string Open = "OPEN";
    public const string Investigating = "INVESTIGATING";
    public const string Resolved = "RESOLVED";
    public const string Dismissed = "DISMISSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string RuleCode { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string Severity { get; private set; } = Medium;
    public string Payload { get; private set; } = "{}";
    public string Status { get; private set; } = Open;
    public DateTimeOffset DetectedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private AnomalyEvent()
    {
    }

    private AnomalyEvent(string ruleCode, string entityType, Guid entityId,
        string severity, string payload)
    {
        Id = Guid.NewGuid();
        RuleCode = ruleCode;
        EntityType = entityType;
        EntityId = entityId;
        Severity = severity;
        Payload = payload;
        DetectedAt = DateTimeOffset.UtcNow;
    }

    public static Result<AnomalyEvent> Create(string ruleCode, string entityType,
        Guid entityId, string? severity, string? payload)
    {
        if (string.IsNullOrWhiteSpace(ruleCode))
        {
            return Result<AnomalyEvent>.Failure(Errors.Validation(
                "RuleCode is required."));
        }

        if (string.IsNullOrWhiteSpace(entityType))
        {
            return Result<AnomalyEvent>.Failure(Errors.Validation(
                "EntityType is required."));
        }

        if (entityId == Guid.Empty)
        {
            return Result<AnomalyEvent>.Failure(Errors.Validation(
                "EntityId is required."));
        }

        var resolvedSeverity = string.IsNullOrWhiteSpace(severity)
            ? Medium
            : severity.Trim().ToUpperInvariant();
        if (resolvedSeverity is not Low and not Medium and not High and not Critical)
        {
            return Result<AnomalyEvent>.Failure(Errors.Validation(
                "Severity must be LOW, MEDIUM, HIGH or CRITICAL."));
        }

        var resolvedPayload = string.IsNullOrWhiteSpace(payload) ? "{}" : payload;
        return Result<AnomalyEvent>.Success(new AnomalyEvent(
            ruleCode.Trim(), entityType.Trim(), entityId, resolvedSeverity,
            resolvedPayload));
    }

    public Result StartInvestigation()
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN anomaly can move to INVESTIGATING."));
        }

        Status = Investigating;
        return Result.Success();
    }

    public Result Resolve()
    {
        if (Status is not Open and not Investigating)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or INVESTIGATING anomaly can be resolved."));
        }

        Status = Resolved;
        return Result.Success();
    }

    public Result Dismiss()
    {
        if (Status is not Open and not Investigating)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or INVESTIGATING anomaly can be dismissed."));
        }

        Status = Dismissed;
        return Result.Success();
    }
}
