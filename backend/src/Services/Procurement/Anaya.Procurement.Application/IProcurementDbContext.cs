using Anaya.Procurement.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application;

/// <summary>
/// The slice of the procurement DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>ProcurementDbContext</c> implements this interface, and a
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IProcurementDbContext
{
    DbSet<Supplier> Suppliers { get; }
    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<GoodsReceiptLine> GoodsReceiptLines { get; }
    DbSet<SupplierInvoice> SupplierInvoices { get; }
    DbSet<ThreeWayMatch> ThreeWayMatches { get; }
    DbSet<SupplierReturn> SupplierReturns { get; }
    DbSet<SupplierPriceTerm> SupplierPriceTerms { get; }
    DbSet<MatchToleranceConfig> MatchToleranceConfigs { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
