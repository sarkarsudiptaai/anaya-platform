using Anaya.Customer.Domain;

namespace Anaya.Customer.Application.Repositories;

public interface ICustomerRepository : IRepository<Domain.Customer>
{
    /// <summary>Code is unique per tenant; the handler checks it before insert.</summary>
    Task<Domain.Customer?> GetByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>Slice 10 (D-3): normalised phone is the identity key, unique
    /// per tenant among live (non-merged, non-erased) customers.</summary>
    Task<Domain.Customer?> GetByPhoneAsync(string normalizedPhone,
        CancellationToken ct = default);
}

public interface ILoyaltyAccountRepository : IRepository<LoyaltyAccount>
{
    /// <summary>One account per customer (customer_id is UNIQUE in the DDL).</summary>
    Task<LoyaltyAccount?> GetByCustomerIdAsync(Guid customerId, CancellationToken ct = default);
}

public interface ILoyaltyTransactionRepository : IRepository<LoyaltyTransaction>
{
    /// <summary>S-E13.6: idempotency-key lookup (unique per tenant).</summary>
    Task<LoyaltyTransaction?> GetByIdempotencyKeyAsync(string idempotencyKey,
        CancellationToken ct = default);
}

public interface ILoyaltyTierRepository : IRepository<LoyaltyTier>
{
}

public interface ICustomerAddressRepository : IRepository<CustomerAddress>
{
}

public interface ILoyaltyPointsLotRepository : IRepository<LoyaltyPointsLot>
{
    /// <summary>Open lots for an account, oldest expiry first (FIFO).</summary>
    Task<IReadOnlyList<LoyaltyPointsLot>> ListOpenByAccountAsync(Guid accountId,
        CancellationToken ct = default);

    /// <summary>Lots past expiry with points remaining (expiry sweep).</summary>
    Task<IReadOnlyList<LoyaltyPointsLot>> ListExpiredOpenAsync(DateTimeOffset now,
        int take, CancellationToken ct = default);
}

public interface ICustomerSegmentRepository : IRepository<CustomerSegment>
{
}

public interface ICampaignRepository : IRepository<Campaign>
{
}

public interface ICouponRepository : IRepository<Coupon>
{
    Task<Coupon?> GetByCodeAsync(string code, CancellationToken ct = default);
}

public interface ICustomerCreditAccountRepository : IRepository<CustomerCreditAccount>
{
    Task<CustomerCreditAccount?> GetByCustomerIdAsync(Guid customerId,
        CancellationToken ct = default);
}

public interface ICustomerCreditTransactionRepository
    : IRepository<CustomerCreditTransaction>
{
    Task<CustomerCreditTransaction?> GetByIdempotencyKeyAsync(string idempotencyKey,
        CancellationToken ct = default);
}

public interface ICustomerAuditLogRepository : IRepository<CustomerAuditLog>
{
}
