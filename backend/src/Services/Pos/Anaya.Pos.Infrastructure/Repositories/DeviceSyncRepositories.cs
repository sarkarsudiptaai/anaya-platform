using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Enrolled devices (S-E3.1).</summary>
public sealed class DeviceRepository : EfRepository<EnrolledDevice>, IDeviceRepository
{
    public DeviceRepository(PosDbContext db) : base(db) { }
}

/// <summary>Store assortment (S-E3.3).</summary>
public sealed class StoreAssortmentRepository
    : EfRepository<StoreAssortment>, IStoreAssortmentRepository
{
    public StoreAssortmentRepository(PosDbContext db) : base(db) { }
}

/// <summary>Store price-list assignments (S-E2.11 remainder).</summary>
public sealed class StorePriceListAssignmentRepository
    : EfRepository<StorePriceListAssignment>, IStorePriceListAssignmentRepository
{
    public StorePriceListAssignmentRepository(PosDbContext db) : base(db) { }
}

/// <summary>Master pack projection + change feed + acks (S-E3.2). Tenant
/// query filters on the DbContext scope every read.</summary>
public sealed class MasterPackRepository : IMasterPackRepository
{
    private readonly PosDbContext _db;
    public MasterPackRepository(PosDbContext db) => _db = db;

    public Task<MasterPackItem?> GetItemAsync(string scopeKey, string entityType,
        Guid entityId, CancellationToken ct = default) =>
        _db.MasterPackItems.FirstOrDefaultAsync(
            i => i.ScopeKey == scopeKey && i.EntityType == entityType
                && i.EntityId == entityId, ct);

    public void AddItem(MasterPackItem item) => _db.MasterPackItems.Add(item);
    public void AddChange(MasterChange change) => _db.MasterChanges.Add(change);
    public void AddAck(DeviceSyncAck ack) => _db.DeviceSyncAcks.Add(ack);

    public async Task<long> LatestVersionAsync(CancellationToken ct = default) =>
        await _db.MasterChanges.MaxAsync(c => (long?)c.PackVersion, ct) ?? 0;

    public async Task<IReadOnlyList<MasterPackItem>> SnapshotItemsAsync(
        IReadOnlyCollection<string> scopeKeys, CancellationToken ct = default) =>
        await _db.MasterPackItems
            .Where(i => scopeKeys.Contains(i.ScopeKey))
            .OrderBy(i => i.EntityType).ThenBy(i => i.EntityId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<MasterChange>> ChangesSinceAsync(
        IReadOnlyCollection<string> scopeKeys, long sinceVersion, int limit,
        CancellationToken ct = default) =>
        await _db.MasterChanges
            .Where(c => scopeKeys.Contains(c.ScopeKey) && c.PackVersion > sinceVersion)
            .OrderBy(c => c.PackVersion)
            .Take(limit)
            .ToListAsync(ct);

    public Task<MasterPackItem?> GetSkuItemAsync(Guid skuId, CancellationToken ct = default) =>
        _db.MasterPackItems.FirstOrDefaultAsync(
            i => i.ScopeKey == "ALL" && i.EntityType == MasterPackItem.Sku
                && i.EntityId == skuId, ct);
}
