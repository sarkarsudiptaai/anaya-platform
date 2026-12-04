using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for StockReservations.</summary>
public sealed class StockReservationRepository : EfRepository<StockReservation>, IStockReservationRepository
{
    public StockReservationRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
