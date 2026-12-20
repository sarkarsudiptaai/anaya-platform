using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Infrastructure.Repositories;

/// <summary>Aggregate repository for LoyaltyTransactions.</summary>
public sealed class LoyaltyTransactionRepository : EfRepository<LoyaltyTransaction>, ILoyaltyTransactionRepository
{
    public LoyaltyTransactionRepository(CustomerDbContext db)
        : base(db)
    {
    }

    public async Task<LoyaltyTransaction?> GetByIdempotencyKeyAsync(
        string idempotencyKey, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(
            t => t.IdempotencyKey == idempotencyKey, ct);
    }
}
