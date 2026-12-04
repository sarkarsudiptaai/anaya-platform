using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for StorageLocations.</summary>
public sealed class StorageLocationRepository : EfRepository<StorageLocation>, IStorageLocationRepository
{
    public StorageLocationRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
