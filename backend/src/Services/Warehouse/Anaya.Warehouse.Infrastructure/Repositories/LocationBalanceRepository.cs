using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;
using Microsoft.EntityFrameworkCore;
namespace Anaya.Warehouse.Infrastructure.Repositories;
public sealed class LocationBalanceRepository : EfRepository<LocationBalance>, ILocationBalanceRepository
{
    public LocationBalanceRepository(WarehouseDbContext db) : base(db) { }
    public async Task<LocationBalance?> GetAsync(Guid warehouseId, Guid locationId, Guid skuId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(b => b.WarehouseId == warehouseId && b.LocationId == locationId && b.SkuId == skuId)
           ?? await Set.FirstOrDefaultAsync(b => b.WarehouseId == warehouseId && b.LocationId == locationId && b.SkuId == skuId, ct);
}
public sealed class ShortPickExceptionRepository : EfRepository<ShortPickException>, IShortPickExceptionRepository
{
    public ShortPickExceptionRepository(WarehouseDbContext db) : base(db) { }
}
