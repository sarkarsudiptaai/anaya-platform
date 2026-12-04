using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for Warehouses.</summary>
public sealed class WarehouseRepository : EfRepository<Domain.Warehouse>, IWarehouseRepository
{
    public WarehouseRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
