using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for OfflineSyncQueue entries.</summary>
public sealed class OfflineSyncQueueRepository : EfRepository<OfflineSyncQueue>,
    IOfflineSyncQueueRepository
{
    public OfflineSyncQueueRepository(PosDbContext db) : base(db)
    {
    }

    public async Task<int> CountUnsyncedForSessionAsync(Guid daySessionId,
        CancellationToken ct = default)
    {
        var saleIds = Db.Sales.Where(s => s.DaySessionId == daySessionId).Select(s => s.Id);
        return await Db.OfflineSyncQueue.CountAsync(
            q => q.Status != OfflineSyncQueue.Synced && saleIds.Contains(q.DocumentId), ct);
    }
}
