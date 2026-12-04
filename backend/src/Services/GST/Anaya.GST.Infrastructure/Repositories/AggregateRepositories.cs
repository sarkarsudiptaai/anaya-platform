using Anaya.GST.Application.Repositories;
using Anaya.GST.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Infrastructure.Repositories;

/// <summary>Aggregate repository for GstFilings.</summary>
public sealed class GstFilingRepository : EfRepository<GstFiling>, IGstFilingRepository
{
    public GstFilingRepository(GstDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for EInvoices.</summary>
public sealed class EInvoiceRepository : EfRepository<EInvoice>, IEInvoiceRepository
{
    public EInvoiceRepository(GstDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for EWayBills.</summary>
public sealed class EWayBillRepository : EfRepository<EWayBill>, IEWayBillRepository
{
    public EWayBillRepository(GstDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for GstLedgerEntries.</summary>
public sealed class GstLedgerEntryRepository : EfRepository<GstLedgerEntry>, IGstLedgerEntryRepository
{
    public GstLedgerEntryRepository(GstDbContext db)
        : base(db)
    {
    }

    /// <summary>
    /// Total ITC the ledger states for one document (the sum of
    /// <c>itc_claimed</c> across its entries). The ITC cap rule reads
    /// through this — a claim may not exceed what the ledger states.
    /// </summary>
    public async Task<decimal> GetTotalItcClaimedAsync(Guid documentId,
        CancellationToken ct = default)
    {
        return await Set
            .Where(e => e.DocumentId == documentId)
            .SumAsync(e => e.ItcClaimed, ct);
    }
}

/// <summary>Aggregate repository for ItcClaims.</summary>
public sealed class ItcClaimRepository : EfRepository<ItcClaim>, IItcClaimRepository
{
    public ItcClaimRepository(GstDbContext db)
        : base(db)
    {
    }

    /// <summary>
    /// Total ITC already CLAIMED (not reversed) for one supplier invoice.
    /// The ITC cap rule reads through this.
    /// </summary>
    public async Task<decimal> GetTotalClaimedAsync(Guid supplierInvoiceId,
        CancellationToken ct = default)
    {
        return await Set
            .Where(c => c.SupplierInvoiceId == supplierInvoiceId && c.Status == ItcClaim.Claimed)
            .SumAsync(c => c.ItcAmount, ct);
    }
}

/// <summary>Aggregate repository for Reconciliations.</summary>
public sealed class ReconciliationRepository : EfRepository<Reconciliation>, IReconciliationRepository
{
    public ReconciliationRepository(GstDbContext db)
        : base(db)
    {
    }
}
