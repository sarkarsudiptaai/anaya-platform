using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for CreditChecks.</summary>
public sealed class CreditCheckRepository : EfRepository<CreditCheck>, ICreditCheckRepository
{
    public CreditCheckRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
