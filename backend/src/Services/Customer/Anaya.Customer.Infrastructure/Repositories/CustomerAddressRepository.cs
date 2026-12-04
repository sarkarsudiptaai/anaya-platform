using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for CustomerAddresses.</summary>
public sealed class CustomerAddressRepository : EfRepository<CustomerAddress>, ICustomerAddressRepository
{
    public CustomerAddressRepository(CustomerDbContext db)
        : base(db)
    {
    }
}
