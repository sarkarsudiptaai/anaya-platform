using System.Linq.Expressions;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Application;

/// <summary>
/// Repository design for Entity Framework, aligned with Identity's
/// <c>IRepository&lt;T&gt;</c>: one generic shape across services, so a
/// developer moving between services meets the same methods. Application code
/// depends only on these interfaces — never on a DbContext, never on Npgsql.
/// Infrastructure implements them over <c>PricingDbContext</c>; tests
/// substitute in-memory fakes. Predicates are expressions so EF can translate
/// them to SQL; handlers never compose IQueryable themselves.
/// <c>ListAsync</c> orders deterministically by CreatedAt, then Id.
/// Repositories NEVER call SaveChanges — the handler saves once, so the entity
/// change and the outbox row commit or roll back together.
/// </summary>
public interface IRepository<T> where T : class
{
    Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);
    Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate, PaginationParams paging, CancellationToken ct = default);
    void Add(T entity);
    void Remove(T entity);
}

public interface IPriceListRepository : IRepository<PriceList>
{
    /// <summary>ACTIVE list for the store, else the ACTIVE central list, valid on the date.</summary>
    Task<PriceList?> GetActiveForStoreAsync(Guid? storeId, DateOnly date, CancellationToken ct = default);
}

public interface IPriceListItemRepository : IRepository<PriceListItem>
{
    Task<PriceListItem?> GetCurrentAsync(Guid priceListId, Guid skuId, DateOnly date, CancellationToken ct = default);
    Task<PriceListItem?> GetLatestAsync(Guid priceListId, Guid skuId, CancellationToken ct = default);
}

public interface IDiscountRuleRepository : IRepository<DiscountRule>
{
}

public interface IPromotionRepository : IRepository<Promotion>
{
    Task<IReadOnlyList<Promotion>> ListActiveOnAsync(DateTimeOffset at, CancellationToken ct = default);
}

public interface IPromotionSkuRepository : IRepository<PromotionSku>
{
    Task<IReadOnlyList<PromotionSku>> ListForSkuAsync(Guid skuId, CancellationToken ct = default);
}

public interface IPricingRuleRepository : IRepository<PricingRule>
{
    Task<IReadOnlyList<PricingRule>> ListAllAsync(CancellationToken ct = default);
}

public interface IPriceChangeRequestRepository : IRepository<PriceChangeRequest>
{
}

public interface IPriceHistoryRepository : IRepository<PriceHistory>
{
}

/// <summary>
/// Unit of Work: one SaveChanges commits the entity change and the outbox
/// row together (the outbox writer adds to the same context). Implemented by
/// <c>PricingDbContext</c> itself, like Identity's. No distributed
/// transaction, no cross-service call.
/// </summary>
public interface IPricingUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>
/// Idempotent inbox store. Returns false when the event id was already
/// recorded, so a redelivered CatalogSkuCreated is a no-op, not a duplicate.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}

/// <summary>
/// Permission codes for this service. They must match Identity's
/// <c>PermissionCatalog</c> (pricing.read / pricing.write) — there is no
/// separate pricing.approve code; approving a price change is a write.
/// Authorization is enforced by Shared.Security at the controller, from the
/// "perm" claims in the Identity-minted JWT.
/// </summary>
public static class PricingPermissions
{
    public const string Read = "pricing.read";
    public const string Write = "pricing.write";
}
