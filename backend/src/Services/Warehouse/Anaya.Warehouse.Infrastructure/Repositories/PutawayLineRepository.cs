using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for PutawayLines.</summary>
public sealed class PutawayLineRepository : EfRepository<PutawayLine>, IPutawayLineRepository
{
    public PutawayLineRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
