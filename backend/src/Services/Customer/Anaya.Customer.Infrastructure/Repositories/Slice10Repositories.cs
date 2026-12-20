using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Infrastructure.Repositories;

// Slice 10 Part A aggregate repositories.

public sealed class LoyaltyPointsLotRepository : EfRepository<LoyaltyPointsLot>,
    ILoyaltyPointsLotRepository
{
    public LoyaltyPointsLotRepository(CustomerDbContext db) : base(db)
    {
    }

    public async Task<IReadOnlyList<LoyaltyPointsLot>> ListOpenByAccountAsync(
        Guid accountId, CancellationToken ct = default)
    {
        return await Set
            .Where(l => l.LoyaltyAccountId == accountId && l.RemainingPoints > 0)
            .OrderBy(l => l.ExpiresAt).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LoyaltyPointsLot>> ListExpiredOpenAsync(
        DateTimeOffset now, int take, CancellationToken ct = default)
    {
        return await Set
            .Where(l => l.RemainingPoints > 0 && l.ExpiresAt <= now)
            .OrderBy(l => l.ExpiresAt).ThenBy(l => l.Id)
            .Take(take)
            .ToListAsync(ct);
    }
}

public sealed class CustomerSegmentRepository : EfRepository<CustomerSegment>,
    ICustomerSegmentRepository
{
    public CustomerSegmentRepository(CustomerDbContext db) : base(db)
    {
    }
}

public sealed class CampaignRepository : EfRepository<Campaign>, ICampaignRepository
{
    public CampaignRepository(CustomerDbContext db) : base(db)
    {
    }
}

public sealed class CouponRepository : EfRepository<Coupon>, ICouponRepository
{
    public CouponRepository(CustomerDbContext db) : base(db)
    {
    }

    public async Task<Coupon?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(c => c.Code == code, ct);
    }
}

public sealed class CustomerCreditAccountRepository
    : EfRepository<CustomerCreditAccount>, ICustomerCreditAccountRepository
{
    public CustomerCreditAccountRepository(CustomerDbContext db) : base(db)
    {
    }

    public async Task<CustomerCreditAccount?> GetByCustomerIdAsync(Guid customerId,
        CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
    }
}

public sealed class CustomerCreditTransactionRepository
    : EfRepository<CustomerCreditTransaction>, ICustomerCreditTransactionRepository
{
    public CustomerCreditTransactionRepository(CustomerDbContext db) : base(db)
    {
    }

    public async Task<CustomerCreditTransaction?> GetByIdempotencyKeyAsync(
        string idempotencyKey, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(
            t => t.IdempotencyKey == idempotencyKey, ct);
    }
}

public sealed class CustomerAuditLogRepository : EfRepository<CustomerAuditLog>,
    ICustomerAuditLogRepository
{
    public CustomerAuditLogRepository(CustomerDbContext db) : base(db)
    {
    }
}
