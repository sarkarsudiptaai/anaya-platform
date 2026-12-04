using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for OfflineSyncQueue entries.</summary>
public sealed class OfflineSyncQueueRepository : EfRepository<OfflineSyncQueue>, IOfflineSyncQueueRepository
{
    public OfflineSyncQueueRepository(PosDbContext db)
        : base(db)
    {
    }
}
