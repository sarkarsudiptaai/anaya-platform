using Anaya.Customer.Domain;

namespace Anaya.Customer.Application.Repositories;

public interface ICustomerRepository : IRepository<Domain.Customer>
{
    /// <summary>Code is unique per tenant; the handler checks it before insert.</summary>
    Task<Domain.Customer?> GetByCodeAsync(string code, CancellationToken ct = default);
}

public interface ILoyaltyAccountRepository : IRepository<LoyaltyAccount>
{
    /// <summary>One account per customer (customer_id is UNIQUE in the DDL).</summary>
    Task<LoyaltyAccount?> GetByCustomerIdAsync(Guid customerId, CancellationToken ct = default);
}

public interface ILoyaltyTransactionRepository : IRepository<LoyaltyTransaction>
{
}

public interface ILoyaltyTierRepository : IRepository<LoyaltyTier>
{
}

public interface ICustomerAddressRepository : IRepository<CustomerAddress>
{
}
