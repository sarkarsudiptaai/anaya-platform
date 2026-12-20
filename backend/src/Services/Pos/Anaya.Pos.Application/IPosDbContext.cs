using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Application;

/// <summary>
/// The slice of the POS DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>PosDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// The entity for the voids table is qualified as <c>Domain.Void</c>: the bare
/// name would be ambiguous with <c>System.Void</c>.
/// </summary>
public interface IPosDbContext
{
    DbSet<DaySession> DaySessions { get; }
    DbSet<Sale> Sales { get; }
    DbSet<SaleLine> SaleLines { get; }
    DbSet<SalePayment> SalePayments { get; }
    DbSet<Domain.Void> Voids { get; }
    DbSet<OfflineSyncQueue> OfflineSyncQueue { get; }
    DbSet<SyncConflict> SyncConflicts { get; }
    DbSet<PosAuditLog> PosAuditLogs { get; }
    DbSet<EnrolledDevice> EnrolledDevices { get; }
    DbSet<StoreAssortment> StoreAssortments { get; }
    DbSet<StorePriceListAssignment> StorePriceListAssignments { get; }
    DbSet<MasterPackItem> MasterPackItems { get; }
    DbSet<MasterChange> MasterChanges { get; }
    DbSet<DeviceSyncAck> DeviceSyncAcks { get; }
    DbSet<OfflineIngestion> OfflineIngestions { get; }
    DbSet<HandheldTask> HandheldTasks { get; }
    DbSet<LabelPrintJob> LabelPrintJobs { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
