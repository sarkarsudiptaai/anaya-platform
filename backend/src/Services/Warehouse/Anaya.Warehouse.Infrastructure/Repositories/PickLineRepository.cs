using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for PickLines.</summary>
public sealed class PickLineRepository : EfRepository<PickLine>, IPickLineRepository
{
    public PickLineRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
