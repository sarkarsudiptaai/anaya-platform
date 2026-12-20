using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// A human-owned case opened from an anomaly or a failure. The case number
/// is client-supplied (document numbers are client-supplied per M01) and
/// unique per tenant. Lifecycle: OPEN → INVESTIGATING → RESOLVED → CLOSED.
/// Only the title is editable, and only while the case is being worked
/// (OPEN/INVESTIGATING). Resolving directly from OPEN is allowed —
/// investigation is a working state, not a gate. Closing records ClosedAt
/// and is terminal. Deleting is allowed only while OPEN, before anyone has
/// worked the case; a case that has been investigated, resolved or closed
/// is history and is never deleted.
/// </summary>
public sealed class ExceptionCase : IAuditable
{
    public const string Open = "OPEN";
    public const string Investigating = "INVESTIGATING";
    public const string Resolved = "RESOLVED";
    public const string Closed = "CLOSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string CaseNumber { get; private set; } = string.Empty;
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Status { get; private set; } = Open;
    public Guid? AssignedTo { get; private set; }
    // Slice 13 (S-E14.5/S-E14.8): deterministic detection + SLA.
    public string? Severity { get; private set; }
    public string? RuleCode { get; private set; }
    public string? CorrelationKey { get; private set; }
    public DateTimeOffset? SlaDueAt { get; private set; }
    public int EscalationLevel { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }

    public void SetDetection(string severity, string ruleCode, string correlationKey,
        DateTimeOffset slaDueAt)
    {
        Severity = severity; RuleCode = ruleCode;
        CorrelationKey = correlationKey; SlaDueAt = slaDueAt;
    }

    public void SetEscalation(int level) => EscalationLevel = level;
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ExceptionCase()
    {
    }

    private ExceptionCase(string caseNumber, string sourceType, Guid sourceId,
        string title, Guid? assignedTo)
    {
        Id = Guid.NewGuid();
        CaseNumber = caseNumber;
        SourceType = sourceType;
        SourceId = sourceId;
        Title = title;
        AssignedTo = assignedTo;
        OpenedAt = DateTimeOffset.UtcNow;
    }

    public static Result<ExceptionCase> Create(string caseNumber, string sourceType,
        Guid sourceId, string title, Guid? assignedTo)
    {
        if (string.IsNullOrWhiteSpace(caseNumber))
        {
            return Result<ExceptionCase>.Failure(Errors.Validation(
                "CaseNumber is required."));
        }

        if (string.IsNullOrWhiteSpace(sourceType))
        {
            return Result<ExceptionCase>.Failure(Errors.Validation(
                "SourceType is required."));
        }

        if (sourceId == Guid.Empty)
        {
            return Result<ExceptionCase>.Failure(Errors.Validation(
                "SourceId is required."));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Result<ExceptionCase>.Failure(Errors.Validation(
                "Title is required."));
        }

        if (assignedTo == Guid.Empty)
        {
            return Result<ExceptionCase>.Failure(Errors.Validation(
                "AssignedTo must be empty or a valid id."));
        }

        return Result<ExceptionCase>.Success(new ExceptionCase(
            caseNumber.Trim(), sourceType.Trim(), sourceId, title.Trim(),
            assignedTo));
    }

    /// <summary>Only the title is editable, and only while the case is being worked.</summary>
    public Result Update(string title)
    {
        if (Status is not Open and not Investigating)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or INVESTIGATING case can be updated."));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Result.Failure(Errors.Validation("Title is required."));
        }

        Title = title.Trim();
        return Result.Success();
    }

    /// <summary>Names who works the case. Re-assignment is allowed while the case is being worked.</summary>
    public Result Assign(Guid assignedTo)
    {
        if (Status is not Open and not Investigating)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or INVESTIGATING case can be assigned."));
        }

        if (assignedTo == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("AssignedTo is required."));
        }

        AssignedTo = assignedTo;
        return Result.Success();
    }

    public Result StartInvestigation()
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN case can move to INVESTIGATING."));
        }

        Status = Investigating;
        return Result.Success();
    }

    public Result Resolve()
    {
        if (Status is not Open and not Investigating)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or INVESTIGATING case can be resolved."));
        }

        Status = Resolved;
        ResolvedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status != Resolved)
        {
            return Result.Failure(Errors.Validation(
                "Only a RESOLVED case can be closed."));
        }

        Status = Closed;
        ClosedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}
