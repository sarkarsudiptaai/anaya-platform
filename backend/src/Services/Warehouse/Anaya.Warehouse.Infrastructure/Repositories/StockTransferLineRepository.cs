using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for StockTransferLines.</summary>
public sealed class StockTransferLineRepository : EfRepository<StockTransferLine>, IStockTransferLineRepository
{
    public StockTransferLineRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
