using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for SalePayments.</summary>
public sealed class SalePaymentRepository : EfRepository<SalePayment>, ISalePaymentRepository
{
    public SalePaymentRepository(PosDbContext db) : base(db)
    {
    }

    public async Task<decimal> SumCountingTowardTotalAsync(Guid saleId,
        CancellationToken ct = default) =>
        await Db.SalePayments
            .Where(p => p.SaleId == saleId
                && (p.Status == SalePayment.Authorised || p.Status == SalePayment.Captured))
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
}
