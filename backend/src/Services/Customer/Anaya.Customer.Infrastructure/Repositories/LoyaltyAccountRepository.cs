using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for LoyaltyAccounts.</summary>
public sealed class LoyaltyAccountRepository : EfRepository<LoyaltyAccount>, ILoyaltyAccountRepository
{
    public LoyaltyAccountRepository(CustomerDbContext db)
        : base(db)
    {
    }

    /// <summary>One account per customer (customer_id is UNIQUE in the DDL).</summary>
    public async Task<LoyaltyAccount?> GetByCustomerIdAsync(Guid customerId, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
    }
}
