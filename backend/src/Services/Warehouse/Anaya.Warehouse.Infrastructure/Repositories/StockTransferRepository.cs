using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Infrastructure.Repositories;

/// <summary>Aggregate repository for StockTransfers.</summary>
public sealed class StockTransferRepository : EfRepository<StockTransfer>, IStockTransferRepository
{
    public StockTransferRepository(WarehouseDbContext db)
        : base(db)
    {
    }
}
