using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for LoyaltyTiers.</summary>
public sealed class LoyaltyTierRepository : EfRepository<LoyaltyTier>, ILoyaltyTierRepository
{
    public LoyaltyTierRepository(CustomerDbContext db)
        : base(db)
    {
    }
}
