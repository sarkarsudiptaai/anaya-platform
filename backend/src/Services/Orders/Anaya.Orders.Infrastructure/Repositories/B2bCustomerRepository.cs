using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for B2bCustomers.</summary>
public sealed class B2bCustomerRepository : EfRepository<B2bCustomer>, IB2bCustomerRepository
{
    public B2bCustomerRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
