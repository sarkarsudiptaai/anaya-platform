using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for StockAllocations.</summary>
public sealed class StockAllocationRepository : EfRepository<StockAllocation>, IStockAllocationRepository
{
    public StockAllocationRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
