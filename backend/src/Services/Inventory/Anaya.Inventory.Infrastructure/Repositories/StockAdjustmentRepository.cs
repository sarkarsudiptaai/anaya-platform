using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for StockAdjustments.</summary>
public sealed class StockAdjustmentRepository : EfRepository<StockAdjustment>, IStockAdjustmentRepository
{
    public StockAdjustmentRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
