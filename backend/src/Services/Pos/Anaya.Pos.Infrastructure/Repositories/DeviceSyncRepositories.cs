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

    public Task<MasterPackItem?> GetPriceItemAsync(Guid priceListId, Guid skuId,
        CancellationToken ct = default) =>
        _db.MasterPackItems.FirstOrDefaultAsync(
            i => i.ScopeKey == MasterPackItem.PriceListScope(priceListId)
                && i.EntityType == MasterPackItem.Price && i.EntityId == skuId, ct);

    public async Task<IReadOnlyList<MasterPackItem>> ListItemsAsync(string scopeKey,
        string entityType, CancellationToken ct = default) =>
        await _db.MasterPackItems
            .Where(i => i.ScopeKey == scopeKey && i.EntityType == entityType)
            .ToListAsync(ct);
}

/// <summary>Offline ingestion ledger (S-E4.2) with real queue summaries
/// for the fleet view (S-E4.6).</summary>
public sealed class OfflineIngestionRepository : EfRepository<OfflineIngestion>,
    Anaya.Pos.Application.Repositories.IOfflineIngestionRepository
{
    public OfflineIngestionRepository(PosDbContext db) : base(db) { }

    public async Task<IReadOnlyList<Anaya.Pos.Application.Repositories.IngestionDeviceSummary>>
        SummariesAsync(IReadOnlyCollection<Guid> deviceIds,
            CancellationToken ct = default)
    {
        if (deviceIds.Count == 0)
            return Array.Empty<Anaya.Pos.Application.Repositories.IngestionDeviceSummary>();
        var rows = await Db.OfflineIngestions
            .Where(i => deviceIds.Contains(i.DeviceId))
            .GroupBy(i => i.DeviceId)
            .Select(g => new
            {
                DeviceId = g.Key,
                Accepted = g.Count(i => i.Status == OfflineIngestion.Accepted),
                Rejected = g.Count(i => i.Status == OfflineIngestion.Rejected),
                OldestRejected = g
                    .Where(i => i.Status == OfflineIngestion.Rejected)
                    .Min(i => (DateTimeOffset?)i.FirstReceivedAt),
                RejectedValue = g
                    .Where(i => i.Status == OfflineIngestion.Rejected)
                    .Sum(i => (decimal?)i.GrandTotal) ?? 0m,
            })
            .ToListAsync(ct);
        var conflicts = await Db.SyncConflicts
            .Where(c => c.DeviceId != null && deviceIds.Contains(c.DeviceId.Value)
                && c.Status == SyncConflict.Open)
            .GroupBy(c => c.DeviceId!.Value)
            .Select(g => new
            {
                DeviceId = g.Key,
                Open = g.Count(),
                Oldest = g.Min(c => (DateTimeOffset?)c.CreatedAt),
            })
            .ToListAsync(ct);
        return deviceIds.Select(id =>
        {
            var row = rows.FirstOrDefault(r => r.DeviceId == id);
            var conflict = conflicts.FirstOrDefault(c => c.DeviceId == id);
            var oldest = new[] { row?.OldestRejected, conflict?.Oldest }
                .Where(x => x.HasValue).Min();
            return new Anaya.Pos.Application.Repositories.IngestionDeviceSummary(
                id, row?.Accepted ?? 0, row?.Rejected ?? 0,
                conflict?.Open ?? 0, oldest, row?.RejectedValue ?? 0m);
        }).ToList();
    }

    public Task<int> CountRejectedForSessionAsync(Guid daySessionId,
        CancellationToken ct = default) =>
        Db.OfflineIngestions.CountAsync(
            i => i.ClaimedDaySessionId == daySessionId
                && i.Status == OfflineIngestion.Rejected, ct);
}

/// <summary>Slice 6 lifecycle repositories.</summary>
public sealed class ShiftSessionRepository : EfRepository<ShiftSession>,
    IShiftSessionRepository
{
    public ShiftSessionRepository(PosDbContext db) : base(db) { }
}

public sealed class CashMovementRepository : EfRepository<CashMovement>,
    ICashMovementRepository
{
    public CashMovementRepository(PosDbContext db) : base(db) { }
}

public sealed class DayCloseReportRepository : EfRepository<DayCloseReport>,
    IDayCloseReportRepository
{
    public DayCloseReportRepository(PosDbContext db) : base(db) { }
}

public sealed class InvoiceSeriesRepository : EfRepository<InvoiceSeries>,
    IInvoiceSeriesRepository
{
    public InvoiceSeriesRepository(PosDbContext db) : base(db) { }
}

public sealed class SaleLineVoidRepository : EfRepository<SaleLineVoid>,
    ISaleLineVoidRepository
{
    public SaleLineVoidRepository(PosDbContext db) : base(db) { }
}

/// <summary>Handheld task inbox (S-E6.8).</summary>
public sealed class HandheldTaskRepository
    : EfRepository<HandheldTask>, IHandheldTaskRepository
{
    public HandheldTaskRepository(PosDbContext db) : base(db) { }
}

/// <summary>Label print queue (S-E6.7).</summary>
public sealed class LabelPrintJobRepository
    : EfRepository<LabelPrintJob>, ILabelPrintJobRepository
{
    public LabelPrintJobRepository(PosDbContext db) : base(db) { }
}
