using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for SalePayments.</summary>
public sealed class SalePaymentRepository : EfRepository<SalePayment>, ISalePaymentRepository
{
    public SalePaymentRepository(PosDbContext db)
        : base(db)
    {
    }
}
