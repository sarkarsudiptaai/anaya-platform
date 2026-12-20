using Anaya.Production.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application;

/// <summary>
/// The slice of the production DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>ProductionDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IProductionDbContext
{
    DbSet<Bom> Boms { get; }
    DbSet<BomLine> BomLines { get; }
    DbSet<WorkCentre> WorkCentres { get; }
    DbSet<WorkOrder> WorkOrders { get; }
    DbSet<RawMaterialIssue> RawMaterialIssues { get; }
    DbSet<ProductionReceipt> ProductionReceipts { get; }
    DbSet<QcInspection> QcInspections { get; }
    DbSet<ByProduct> ByProducts { get; }
    DbSet<ScrapRecord> ScrapRecords { get; }
    DbSet<Subcontractor> Subcontractors { get; }
    DbSet<SubcontractOrder> SubcontractOrders { get; }
    DbSet<ProductionCost> ProductionCosts { get; }
    DbSet<RoutingOperation> RoutingOperations { get; }
    DbSet<SubcontractLeg> SubcontractLegs { get; }
    DbSet<ProductionActual> ProductionActuals { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
