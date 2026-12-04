using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for Fulfilments.</summary>
public sealed class FulfilmentRepository : EfRepository<Fulfilment>, IFulfilmentRepository
{
    public FulfilmentRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
