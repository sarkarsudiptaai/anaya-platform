using Anaya.GST.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application;

/// <summary>
/// The slice of the GST DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>GstDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IGstDbContext
{
    DbSet<GstFiling> GstFilings { get; }
    DbSet<EInvoice> EInvoices { get; }
    DbSet<EWayBill> EWayBills { get; }
    DbSet<GstLedgerEntry> GstLedgerEntries { get; }
    DbSet<ItcClaim> ItcClaims { get; }
    DbSet<Reconciliation> Reconciliations { get; }
    // Slice 12.
    DbSet<GstRegistration> GstRegistrations { get; }
    DbSet<GstLedgerLine> GstLedgerLines { get; }
    DbSet<GstCreditNote> GstCreditNotes { get; }
    DbSet<Gstr2bLine> Gstr2bLines { get; }
    DbSet<ItcMismatchCase> ItcMismatchCases { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
