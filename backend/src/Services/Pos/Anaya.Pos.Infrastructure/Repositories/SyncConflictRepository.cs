using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for SyncConflicts.</summary>
public sealed class SyncConflictRepository : EfRepository<SyncConflict>, ISyncConflictRepository
{
    public SyncConflictRepository(PosDbContext db)
        : base(db)
    {
    }
}
