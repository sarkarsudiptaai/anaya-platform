using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

// ---- Devices (S-E3.1) ----
public sealed record CreateDeviceRequest(Guid StoreId, Guid? TillId, string DeviceType,
    string Code, string Name, Guid? PriceListId = null);

/// <summary>EnrolmentCode is returned ONCE at create/reissue; only its hash
/// is stored. The device presents it to enrol and receives its credential.</summary>
public sealed record CreateDeviceResponse(DeviceResponse Device, string EnrolmentCode,
    DateTimeOffset EnrolmentExpiresAt);

public sealed record EnrolDeviceRequest(string DeviceCode, string EnrolmentCode,
    string? AppVersion = null, string? Platform = null, string? Capabilities = null,
    string? PeripheralProfile = null);

/// <summary>DeviceCredential is returned ONCE at enrolment; only its hash
/// is stored. The device presents it as X-Device-Credential thereafter.</summary>
public sealed record EnrolDeviceResponse(DeviceResponse Device, string DeviceCredential,
    Guid? EffectivePriceListId);

public sealed record RevokeDeviceRequest(string? Reason = null);
public sealed record AssignPriceListRequest(Guid? PriceListId);

public sealed record HeartbeatRequest(string? AppVersion = null, int QueueDepth = 0,
    DateTimeOffset? OldestQueuedAt = null, decimal QueuedValue = 0,
    string? PrinterStatus = null, string? Capabilities = null,
    string? PeripheralProfile = null);

public sealed record DeviceResponse(Guid Id, Guid StoreId, Guid? TillId, string DeviceType,
    string Code, string Name, string Status, Guid? PriceListId, string? Capabilities,
    string? PeripheralProfile, string? AppVersion, string? Platform,
    DateTimeOffset? LastSeenAt, long AckedPackVersion, DateTimeOffset? AckedAt,
    int QueueDepth, DateTimeOffset? OldestQueuedAt, decimal QueuedValue,
    string? PrinterStatus, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    long LastIngestedSequence = 0, DateTimeOffset? LastIngestedAt = null)
{
    public static DeviceResponse From(EnrolledDevice e) => new(e.Id, e.StoreId, e.TillId,
        e.DeviceType, e.Code, e.Name, e.Status, e.PriceListId, e.Capabilities,
        e.PeripheralProfile, e.AppVersion, e.Platform, e.LastSeenAt, e.AckedPackVersion,
        e.AckedAt, e.QueueDepth, e.OldestQueuedAt, e.QueuedValue, e.PrinterStatus,
        e.CreatedAt, e.UpdatedAt, e.Version, e.LastIngestedSequence, e.LastIngestedAt);
}

/// <summary>Fleet health row (S-E3.4): online = heartbeat within 5 minutes;
/// sync lag = latest pack version − acked; stale = lag &gt; 0 and ack older
/// than the stale threshold (default 24h, Pos:SyncStaleHours).</summary>
public sealed record DeviceHealthResponse(DeviceResponse Device, bool IsOnline,
    long LatestPackVersion, long SyncLagVersions, bool IsStale,
    DateTimeOffset? LastClosedDayAt, Guid? EffectivePriceListId,
    // Real queue state from ingestion (S-E4.6). Device.QueueDepth etc.
    // remain the device-reported figures for documents not yet uploaded.
    int IngestionRejectedCount = 0, int OpenConflictCount = 0,
    DateTimeOffset? IngestionOldestPendingAt = null,
    decimal IngestionPendingValue = 0);

// ---- Assortment + store price list (S-E3.3, S-E2.11 remainder) ----
public sealed record SetAssortmentRequest(Guid StoreId, Guid SkuId, string Status,
    string? Reason = null);

public sealed record AssortmentResponse(Guid Id, Guid StoreId, Guid SkuId, string Status,
    string? Reason, DateTimeOffset UpdatedAt, int Version)
{
    public static AssortmentResponse From(StoreAssortment e) => new(e.Id, e.StoreId, e.SkuId,
        e.Status, e.Reason, e.UpdatedAt, e.Version);
}

public sealed record AssignStorePriceListRequest(Guid StoreId, Guid PriceListId,
    DateOnly? EffectiveFrom = null);

public sealed record StorePriceListResponse(Guid Id, Guid StoreId, Guid PriceListId,
    DateOnly? EffectiveFrom, DateTimeOffset UpdatedAt, int Version)
{
    public static StorePriceListResponse From(StorePriceListAssignment e) => new(e.Id,
        e.StoreId, e.PriceListId, e.EffectiveFrom, e.UpdatedAt, e.Version);
}

// ---- Master pack sync protocol (S-E3.2) ----
/// <summary>One pack entry. Payload is the full server snapshot JSON for the
/// entity (server wins for masters). Operation DELETE/BLOCK = tombstone:
/// remove/block locally, never sell from a stale copy.</summary>
public sealed record MasterPackEntry(long PackVersion, string ScopeKey, string EntityType,
    Guid EntityId, Guid? SkuId, string Operation, string Payload, bool IsSellable,
    bool IsForced, DateTimeOffset? EffectiveFrom);

/// <summary>Snapshot: full current pack for the device's scopes +
/// CheckpointVersion to ack and to delta from. HasForcedChanges = a
/// block/recall is in the pack and must be applied before selling.</summary>
public sealed record MasterSnapshotResponse(Guid DeviceId, Guid StoreId,
    Guid? EffectivePriceListId, long CheckpointVersion, bool HasForcedChanges,
    IReadOnlyList<MasterPackEntry> Entries);

/// <summary>Delta: changes after SinceVersion, oldest first, capped;
/// NextSinceVersion is the checkpoint to ack / continue from.</summary>
public sealed record MasterDeltaResponse(Guid DeviceId, long SinceVersion,
    long LatestVersion, long NextSinceVersion, bool HasMore, bool HasForcedChanges,
    IReadOnlyList<MasterPackEntry> Entries);

public sealed record AckPackRequest(long PackVersion, string? Checksum = null);

public sealed record AckPackResponse(Guid DeviceId, long AckedPackVersion,
    DateTimeOffset AckedAt, long LatestPackVersion, bool IsStale);
