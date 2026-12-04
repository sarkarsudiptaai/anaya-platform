using Anaya.Shared.Kernel;
using Anaya.Warehouse.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Warehouse.Application;

/// <summary>
/// The slice of the warehouse DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>WarehouseDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IWarehouseDbContext
{
    DbSet<Domain.Warehouse> Warehouses { get; }
    DbSet<StorageLocation> StorageLocations { get; }
    DbSet<Putaway> Putaways { get; }
    DbSet<PutawayLine> PutawayLines { get; }
    DbSet<Pick> Picks { get; }
    DbSet<PickLine> PickLines { get; }
    DbSet<StockTransfer> StockTransfers { get; }
    DbSet<StockTransferLine> StockTransferLines { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
