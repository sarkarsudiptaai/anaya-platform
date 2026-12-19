using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>Store assortment row (S-E3.3 / S-E2.11 remainder): whether a SKU
/// is listed at a store, delisted, blocked, or recalled. BLOCKED/RECALLED
/// is a forced update — it enters the change feed with priority and blocks
/// sale online immediately and offline after the forced sync. A store with
/// any assortment rows sells only LISTED SKUs (adopted, reversible).</summary>
public sealed class StoreAssortment : IAuditable
{
    public const string Listed = "LISTED";
    public const string Delisted = "DELISTED";
    public const string Blocked = "BLOCKED";
    public const string Recalled = "RECALLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public Guid SkuId { get; private set; }
    public string Status { get; private set; } = Listed;
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private StoreAssortment() { }

    public static Result<StoreAssortment> Create(Guid storeId, Guid skuId, string status, string? reason)
    {
        if (storeId == Guid.Empty || skuId == Guid.Empty)
            return Result<StoreAssortment>.Failure(Errors.Validation("StoreId and SkuId are required."));
        var s = Normalize(status);
        if (s is null) return Result<StoreAssortment>.Failure(Errors.Validation(
            "Assortment status must be LISTED, DELISTED, BLOCKED or RECALLED."));
        if (s is Blocked or Recalled && string.IsNullOrWhiteSpace(reason))
            return Result<StoreAssortment>.Failure(Errors.Validation(
                "A block/recall needs a reason (it is shown to the till)."));
        return Result<StoreAssortment>.Success(new StoreAssortment
        {
            Id = Guid.NewGuid(), StoreId = storeId, SkuId = skuId, Status = s,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        });
    }

    public Result SetStatus(string status, string? reason)
    {
        var s = Normalize(status);
        if (s is null) return Result.Failure(Errors.Validation("Unknown assortment status."));
        if (s is Blocked or Recalled && string.IsNullOrWhiteSpace(reason))
            return Result.Failure(Errors.Validation("A block/recall needs a reason."));
        Status = s;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return Result.Success();
    }

    public bool IsSellable => Status == Listed;
    public bool IsForced => Status is Blocked or Recalled;

    private static string? Normalize(string? v)
    {
        var s = (v ?? string.Empty).Trim().ToUpperInvariant();
        return s is Listed or Delisted or Blocked or Recalled ? s : null;
    }
}

/// <summary>Which price list a store sells from (S-E2.11 remainder).
/// One current assignment per store; a device may override it.</summary>
public sealed class StorePriceListAssignment : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public Guid PriceListId { get; private set; }
    public DateOnly? EffectiveFrom { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private StorePriceListAssignment() { }

    public static Result<StorePriceListAssignment> Create(Guid storeId, Guid priceListId,
        DateOnly? effectiveFrom)
    {
        if (storeId == Guid.Empty || priceListId == Guid.Empty)
            return Result<StorePriceListAssignment>.Failure(
                Errors.Validation("StoreId and PriceListId are required."));
        return Result<StorePriceListAssignment>.Success(new StorePriceListAssignment
        {
            Id = Guid.NewGuid(), StoreId = storeId, PriceListId = priceListId,
            EffectiveFrom = effectiveFrom,
        });
    }

    public void Reassign(Guid priceListId, DateOnly? effectiveFrom)
    {
        PriceListId = priceListId; EffectiveFrom = effectiveFrom;
    }
}

/// <summary>
/// Current master-pack projection (S-E3.2): one row per master entity as the
/// till should hold it, fed by Catalog/Pricing propagation consumers
/// (S-E3.5) and assortment writes (S-E3.3). ScopeKey is "ALL" (central),
/// "STORE:{storeId}" or "PRICELIST:{priceListId}". Payload is the full
/// entity snapshot JSON — server wins for masters; the device replaces its
/// copy wholesale. IsSellable=false rows stay in the pack as tombstones so
/// an offline till learns a SKU died instead of selling a stale copy.
/// </summary>
public sealed class MasterPackItem : IAuditable
{
    public const string Sku = "SKU";
    public const string Category = "CATEGORY";
    public const string Uom = "UOM";
    public const string TaxSlab = "TAX_SLAB";
    public const string Price = "PRICE";
    public const string Promotion = "PROMOTION";
    public const string Assortment = "ASSORTMENT";
    /// <summary>HSN master (code + GST rate) so the offline till taxes from
    /// the pack, not from a last-seen cache (Slice 5).</summary>
    public const string Hsn = "HSN";
    // Reserved entity types: protocol supports them, producers land with
    // their modules (customer identity key / stock snapshot are not assumed).
    public const string Customer = "CUSTOMER";
    public const string Stock = "STOCK";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ScopeKey { get; private set; } = "ALL";
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public Guid? SkuId { get; private set; }
    public string Payload { get; private set; } = "{}";
    public bool IsSellable { get; private set; } = true;
    public bool IsForced { get; private set; }
    /// <summary>Change-feed version that last touched this row.</summary>
    public long PackVersion { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private MasterPackItem() { }

    public static string StoreScope(Guid storeId) => $"STORE:{storeId}";
    public static string PriceListScope(Guid priceListId) => $"PRICELIST:{priceListId}";

    public static MasterPackItem Create(string scopeKey, string entityType, Guid entityId,
        Guid? skuId, string payload, bool isSellable, bool isForced)
        => new()
        {
            Id = Guid.NewGuid(), ScopeKey = scopeKey, EntityType = entityType,
            EntityId = entityId, SkuId = skuId, Payload = payload,
            IsSellable = isSellable, IsForced = isForced,
        };

    public void Apply(string payload, bool isSellable, bool isForced, long packVersion)
    {
        Payload = payload; IsSellable = isSellable; IsForced = isForced;
        if (packVersion > 0) PackVersion = packVersion;
    }

    public void StampVersion(long packVersion)
    {
        if (packVersion > 0) PackVersion = packVersion;
    }
}

/// <summary>
/// Append-only master change feed (S-E3.2): every pack mutation gets the
/// next monotonic version (DB identity). A device pulls delta
/// (sinceVersion, latest] for its scopes, applies server-wins, then acks
/// the version. Snapshot = current projection + latest version as the
/// checkpoint. Forced rows (block/recall) must be applied before selling.
/// </summary>
public sealed class MasterChange : IHasTenant, IHasCreatedAt
{
    public const string Upsert = "UPSERT";
    public const string Delete = "DELETE";
    public const string Block = "BLOCK";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>Monotonic pack version (database identity sequence).</summary>
    public long PackVersion { get; private set; }
    public string ScopeKey { get; private set; } = "ALL";
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public Guid? SkuId { get; private set; }
    public string Operation { get; private set; } = Upsert;
    public string Payload { get; private set; } = "{}";
    public bool IsForced { get; private set; }
    public DateTimeOffset? EffectiveFrom { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    private MasterChange() { }

    public static MasterChange Create(string scopeKey, string entityType, Guid entityId,
        Guid? skuId, string operation, string payload, bool isForced,
        DateTimeOffset? effectiveFrom = null)
        => new()
        {
            Id = Guid.NewGuid(), ScopeKey = scopeKey, EntityType = entityType,
            EntityId = entityId, SkuId = skuId, Operation = operation,
            Payload = payload, IsForced = isForced, EffectiveFrom = effectiveFrom,
        };
}

/// <summary>Per-device pack acknowledgement history (S-E3.2): "till on
/// price book vN acked at T" is queryable here, not just on the device row.</summary>
public sealed class DeviceSyncAck : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; private set; }
    public long PackVersion { get; private set; }
    public string? Checksum { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    private DeviceSyncAck() { }

    public static DeviceSyncAck Create(Guid deviceId, long packVersion, string? checksum)
        => new()
        {
            Id = Guid.NewGuid(), DeviceId = deviceId, PackVersion = packVersion,
            Checksum = string.IsNullOrWhiteSpace(checksum) ? null : checksum.Trim(),
        };
}
