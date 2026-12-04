using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for OrderLines.</summary>
public sealed class OrderLineRepository : EfRepository<OrderLine>, IOrderLineRepository
{
    public OrderLineRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
