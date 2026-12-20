using Anaya.Pos.Domain;

namespace Anaya.Pos.Application.Repositories;

/// <summary>Enrolled devices (S-E3.1).</summary>
public interface IDeviceRepository : IRepository<EnrolledDevice> { }

/// <summary>Store assortment (S-E3.3).</summary>
public interface IStoreAssortmentRepository : IRepository<StoreAssortment> { }

/// <summary>Store price-list assignments (S-E2.11 remainder).</summary>
public interface IStorePriceListAssignmentRepository
    : IRepository<StorePriceListAssignment> { }

/// <summary>
/// Master pack projection + change feed + acks (S-E3.2). Repositories never
/// save; the handler/writer saves once so projection, feed and ack commit
/// together. PackVersion is a DB identity: it is populated on the change
/// row after SaveChanges.
/// </summary>
public interface IMasterPackRepository
{
    Task<MasterPackItem?> GetItemAsync(string scopeKey, string entityType, Guid entityId,
        CancellationToken ct = default);
    void AddItem(MasterPackItem item);
    void AddChange(MasterChange change);
    void AddAck(DeviceSyncAck ack);
    Task<long> LatestVersionAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MasterPackItem>> SnapshotItemsAsync(
        IReadOnlyCollection<string> scopeKeys, CancellationToken ct = default);
    Task<IReadOnlyList<MasterChange>> ChangesSinceAsync(
        IReadOnlyCollection<string> scopeKeys, long sinceVersion, int limit,
        CancellationToken ct = default);
    Task<MasterPackItem?> GetSkuItemAsync(Guid skuId, CancellationToken ct = default);
    /// <summary>Current pack price for a SKU in a price-list scope
    /// (ingestion revalidation, S-E4.2).</summary>
    Task<MasterPackItem?> GetPriceItemAsync(Guid priceListId, Guid skuId,
        CancellationToken ct = default);
    /// <summary>All pack items of one entity type in a scope (HSN masters
    /// for tax revalidation).</summary>
    Task<IReadOnlyList<MasterPackItem>> ListItemsAsync(string scopeKey,
        string entityType, CancellationToken ct = default);
}

/// <summary>Handheld task inbox (S-E6.8).</summary>
public interface IHandheldTaskRepository : IRepository<HandheldTask> { }

/// <summary>Label print queue (S-E6.7).</summary>
public interface ILabelPrintJobRepository : IRepository<LabelPrintJob> { }
