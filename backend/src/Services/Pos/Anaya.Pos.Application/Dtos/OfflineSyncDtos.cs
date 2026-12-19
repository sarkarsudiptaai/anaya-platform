using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

public sealed record EnqueueOfflineDocumentRequest(string DocumentType, Guid DocumentId,
    string Payload);

public sealed record MarkOfflineSyncFailedRequest(string? LastError);

public sealed record MarkOfflineSyncConflictRequest(string? LocalPayload,
    string? ServerPayload);

public sealed record OfflineSyncQueueResponse(Guid Id, string DocumentType, Guid DocumentId,
    string Payload, string Status, int Attempts, string? LastError,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OfflineSyncQueueResponse From(OfflineSyncQueue e) => new(e.Id,
        e.DocumentType, e.DocumentId, e.Payload, e.Status, e.Attempts, e.LastError,
        e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record CreateSyncConflictRequest(string DocumentType, Guid DocumentId,
    string? LocalPayload, string? ServerPayload);

/// <summary>ResolvedBy is the JWT actor, never body-supplied (S-E2.1).
/// Action is the executed resolution (S-E4.3): ACCEPT_CHARGED_PRICE,
/// ACCEPT_AS_LATE, REPOST_TO_SESSION (needs TargetDaySessionId),
/// REVERSE_SALE (needs approver step-up), ACKNOWLEDGE. Null = the
/// type's default action.</summary>
public sealed record ResolveSyncConflictRequest(string Resolution,
    string? Action = null, Guid? TargetDaySessionId = null);

public sealed record SyncConflictResponse(Guid Id, string DocumentType, Guid DocumentId,
    string? LocalPayload, string? ServerPayload, string Status, Guid? ResolvedBy,
    string? Resolution, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    string ConflictType = "MANUAL", Guid? DeviceId = null, Guid? IngestionId = null,
    string? Detail = null, string? ExecutedAction = null,
    DateTimeOffset? ExecutedAt = null)
{
    public static SyncConflictResponse From(SyncConflict e) => new(e.Id, e.DocumentType,
        e.DocumentId, e.LocalPayload, e.ServerPayload, e.Status, e.ResolvedBy,
        e.Resolution, e.CreatedAt, e.UpdatedAt, e.Version, e.ConflictType,
        e.DeviceId, e.IngestionId, e.Detail, e.ExecutedAction, e.ExecutedAt);
}
