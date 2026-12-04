using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for Picks.</summary>
public sealed class PickRepository : EfRepository<Pick>, IPickRepository
{
    public PickRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
