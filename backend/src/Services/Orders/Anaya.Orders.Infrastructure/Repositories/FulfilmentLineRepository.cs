using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for FulfilmentLines.</summary>
public sealed class FulfilmentLineRepository : EfRepository<FulfilmentLine>, IFulfilmentLineRepository
{
    public FulfilmentLineRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
