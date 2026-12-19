using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for Sales, with set-based aggregates (S-E2.12).</summary>
public sealed class SaleRepository : EfRepository<Sale>, ISaleRepository
{
    public SaleRepository(PosDbContext db) : base(db)
    {
    }

    public async Task<decimal> GetExpectedCashAsync(DaySession session,
        CancellationToken ct = default)
    {
        // One aggregate query: per COMPLETED/RETURNED sale (training
        // excluded, S-E5.11), cash taken capped at the grand total
        // (overpayment is change), summed server-side. Drawer movements
        // (refunds/payouts/drops, S-E5.6) are added by the close handler.
        var cash = await Db.Sales
            .Where(s => s.DaySessionId == session.Id && !s.IsTraining
                && (s.Status == Sale.Completed || s.Status == Sale.Returned))
            .Select(s => new
            {
                s.GrandTotal,
                CashPaid = Db.SalePayments
                    .Where(p => p.SaleId == s.Id && p.Method == SalePayment.Cash
                        && (p.Status == SalePayment.Authorised
                            || p.Status == SalePayment.Captured))
                    .Sum(p => (decimal?)p.Amount) ?? 0m,
            })
            .ToListAsync(ct);
        return session.OpeningCash + cash.Sum(x => Math.Min(x.CashPaid, x.GrandTotal));
    }

    public Task<int> CountDraftsAsync(Guid daySessionId, CancellationToken ct = default) =>
        Db.Sales.CountAsync(s => s.DaySessionId == daySessionId && s.Status == Sale.Draft, ct);
}
