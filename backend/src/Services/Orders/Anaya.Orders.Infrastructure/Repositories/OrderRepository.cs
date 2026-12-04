using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for Orders.</summary>
public sealed class OrderRepository : EfRepository<Order>, IOrderRepository
{
    public OrderRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
