using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Documents created offline wait here until the store is back online
/// (R3 OFF-01–OFF-10). Lifecycle: QUEUED → SYNCED, FAILED or CONFLICT.
/// A FAILED entry can be retried back to QUEUED; a CONFLICT entry can be
/// retried only once its conflict is resolved (the handler checks for an
/// OPEN conflict on the same document). Payload is the document as JSON text
/// — stored as a string here (the DbContext maps it to jsonb), so the Domain
/// stays free of JSON types, the same shape as the kernel's OutboxEvent.
/// </summary>
public sealed class OfflineSyncQueue : IAuditable
{
    public const string Queued = "QUEUED";
    public const string Synced = "SYNCED";
    public const string Failed = "FAILED";
    public const string Conflict = "CONFLICT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public string Status { get; private set; } = Queued;
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private OfflineSyncQueue()
    {
    }

    private OfflineSyncQueue(string documentType, Guid documentId, string payload)
    {
        Id = Guid.NewGuid();
        DocumentType = documentType;
        DocumentId = documentId;
        Payload = payload;
    }

    public static Result<OfflineSyncQueue> Create(string documentType, Guid documentId,
        string payload)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<OfflineSyncQueue>.Failure(Errors.Validation(
                "DocumentType is required."));
        }

        if (documentId == Guid.Empty)
        {
            return Result<OfflineSyncQueue>.Failure(Errors.Validation(
                "DocumentId is required."));
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            return Result<OfflineSyncQueue>.Failure(Errors.Validation("Payload is required."));
        }

        return Result<OfflineSyncQueue>.Success(new OfflineSyncQueue(documentType.Trim(),
            documentId, payload));
    }

    public Result MarkSynced()
    {
        if (Status != Queued)
        {
            return Result.Failure(Errors.Validation(
                $"Only a QUEUED entry can be marked synced (current status: {Status})."));
        }

        Status = Synced;
        return Result.Success();
    }

    public Result MarkFailed(string? lastError)
    {
        if (Status != Queued)
        {
            return Result.Failure(Errors.Validation(
                $"Only a QUEUED entry can be marked failed (current status: {Status})."));
        }

        Status = Failed;
        Attempts++;
        LastError = string.IsNullOrWhiteSpace(lastError) ? null : lastError.Trim();
        return Result.Success();
    }

    public Result MarkConflict()
    {
        if (Status != Queued)
        {
            return Result.Failure(Errors.Validation(
                $"Only a QUEUED entry can be marked conflict (current status: {Status})."));
        }

        Status = Conflict;
        return Result.Success();
    }

    /// <summary>Returns a FAILED entry to QUEUED for another sync attempt.</summary>
    public Result Retry()
    {
        if (Status != Failed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a FAILED entry can be retried (current status: {Status})."));
        }

        Status = Queued;
        return Result.Success();
    }

    /// <summary>
    /// Returns a CONFLICT entry to QUEUED after its conflict was resolved.
    /// The handler checks no OPEN conflict remains for the document first.
    /// </summary>
    public Result RetryAfterConflictResolved()
    {
        if (Status != Conflict)
        {
            return Result.Failure(Errors.Validation(
                $"Only a CONFLICT entry can be retried after resolution (current status: {Status})."));
        }

        Status = Queued;
        return Result.Success();
    }
}
