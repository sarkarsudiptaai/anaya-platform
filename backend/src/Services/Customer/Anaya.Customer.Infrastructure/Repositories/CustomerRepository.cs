using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for Customers.</summary>
public sealed class CustomerRepository : EfRepository<Domain.Customer>, ICustomerRepository
{
    public CustomerRepository(CustomerDbContext db)
        : base(db)
    {
    }

    /// <summary>Code is unique per tenant; the handler checks it before insert.</summary>
    public async Task<Domain.Customer?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(c => c.Code == code, ct);
    }
}
