using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for SyncConflicts.</summary>
public sealed class SyncConflictRepository : EfRepository<SyncConflict>, ISyncConflictRepository
{
    public SyncConflictRepository(PosDbContext db) : base(db)
    {
    }

    public async Task<int> CountOpenForSessionAsync(Guid daySessionId,
        CancellationToken ct = default)
    {
        var saleIds = Db.Sales.Where(s => s.DaySessionId == daySessionId).Select(s => s.Id);
        return await Db.SyncConflicts.CountAsync(
            c => c.Status == SyncConflict.Open && saleIds.Contains(c.DocumentId), ct);
    }
}
