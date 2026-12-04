using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for Putaways.</summary>
public sealed class PutawayRepository : EfRepository<Putaway>, IPutawayRepository
{
    public PutawayRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
