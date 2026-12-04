using Anaya.GST.Domain;

namespace Anaya.GST.Application.Repositories;

public interface IGstFilingRepository : IRepository<GstFiling>
{
}

public interface IEInvoiceRepository : IRepository<EInvoice>
{
}

public interface IEWayBillRepository : IRepository<EWayBill>
{
}

public interface IGstLedgerEntryRepository : IRepository<GstLedgerEntry>
{
    /// <summary>
    /// Total ITC the ledger states for one document (the sum of
    /// <c>itc_claimed</c> across its entries). The ITC cap rule reads
    /// through this — a claim may not exceed what the ledger states.
    /// </summary>
    Task<decimal> GetTotalItcClaimedAsync(Guid documentId,
        CancellationToken ct = default);
}

public interface IItcClaimRepository : IRepository<ItcClaim>
{
    /// <summary>
    /// Total ITC already CLAIMED (not reversed) for one supplier invoice.
    /// The ITC cap rule reads through this.
    /// </summary>
    Task<decimal> GetTotalClaimedAsync(Guid supplierInvoiceId,
        CancellationToken ct = default);
}

public interface IReconciliationRepository : IRepository<Reconciliation>
{
}
