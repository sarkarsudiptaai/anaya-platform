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
        // One aggregate query: per COMPLETED sale, cash taken capped at the
        // grand total (overpayment is change), summed server-side.
        var cash = await Db.Sales
            .Where(s => s.DaySessionId == session.Id && s.Status == Sale.Completed)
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
