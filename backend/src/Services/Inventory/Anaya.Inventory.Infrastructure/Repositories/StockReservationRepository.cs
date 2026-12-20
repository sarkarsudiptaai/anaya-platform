using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
namespace Anaya.Inventory.Infrastructure.Repositories;
/// <summary>Aggregate repository for StockReservations.</summary>
public sealed class StockReservationRepository : EfRepository<StockReservation>,
    IStockReservationRepository, IExpiredReservationSweep
{
    public StockReservationRepository(InventoryDbContext db) : base(db) { }
    public async Task<IReadOnlyList<StockReservation>> ListExpiredAllTenantsAsync(
        DateTimeOffset now, CancellationToken ct = default)
        => await Set.IgnoreQueryFilters()
            .Where(r => r.Status == StockReservation.Active && r.ExpiresAt != null && r.ExpiresAt <= now)
            .OrderBy(r => r.ExpiresAt).Take(1000).ToListAsync(ct);
}
