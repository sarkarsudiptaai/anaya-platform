using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application;

/// <summary>
/// The slice of the inventory DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>InventoryDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IInventoryDbContext
{
    DbSet<Batch> Batches { get; }
    DbSet<InventoryLedger> InventoryLedger { get; }
    DbSet<StockBalance> StockBalances { get; }
    DbSet<StockReservation> StockReservations { get; }
    DbSet<StockAllocation> StockAllocations { get; }
    DbSet<StockAdjustment> StockAdjustments { get; }
    DbSet<CycleCount> CycleCounts { get; }
    DbSet<CycleCountLine> CycleCountLines { get; }
    DbSet<ReasonCode> ReasonCodes { get; }
    DbSet<BatchBalance> BatchBalances { get; }
    DbSet<SkuStockPolicy> SkuStockPolicies { get; }
    DbSet<SerialUnit> SerialUnits { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
