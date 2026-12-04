using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for LoyaltyTransactions.</summary>
public sealed class LoyaltyTransactionRepository : EfRepository<LoyaltyTransaction>, ILoyaltyTransactionRepository
{
    public LoyaltyTransactionRepository(CustomerDbContext db)
        : base(db)
    {
    }
}
