using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for Deliverys.</summary>
public sealed class DeliveryRepository : EfRepository<Delivery>, IDeliveryRepository
{
    public DeliveryRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
