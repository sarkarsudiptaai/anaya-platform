using System.Linq.Expressions;
using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Tests;

/// <summary>
/// In-memory fakes for the repository interfaces, so handler tests run
/// without PostgreSQL. They mirror the EF implementations' semantics
/// (unique-code checks live in handlers, not here). Authorization is NOT
/// faked: it lives at the controller (Shared.Security) and handlers never
/// see it, so there is no FakeCurrentUser / FakePermissionChecker.
/// </summary>
public sealed class FakeTenantProvider(Guid tenantId) : ITenantProvider
{
    public Guid TenantId { get; } = tenantId;
}

public sealed class FakeUnitOfWork : IPricingUnitOfWork
{
    public int SaveCount { get; private set; }
    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveCount++;
        return Task.FromResult(1);
    }
}

public sealed class FakeOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Events { get; } = new();

    public Task AddAsync(string aggregateType, Guid aggregateId, string eventType, object payload, CancellationToken ct = default)
    {
        Events.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}

public class FakeRepository<T> : IRepository<T> where T : class
{
    protected readonly List<T> Rows = new();

    private static Guid IdOf(T entity) =>
        (Guid)typeof(T).GetProperty("Id")!.GetValue(entity)!;

    private static DateTimeOffset CreatedAtOf(T entity) =>
        (DateTimeOffset)typeof(T).GetProperty("CreatedAt")!.GetValue(entity)!;

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Rows.FirstOrDefault(e => IdOf(e) == id));

    public Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) =>
        Task.FromResult(Rows.AsQueryable().Any(predicate));

    public Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate,
        PaginationParams paging, CancellationToken ct = default)
    {
        var query = Rows.AsQueryable();
        if (predicate is not null) query = query.Where(predicate);
        var ordered = query.OrderBy(CreatedAtOf).ThenBy(IdOf);
        var total = ordered.Count();
        var items = ordered.Skip((paging.Page - 1) * paging.PageSize).Take(paging.PageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, paging.Page, paging.PageSize, total));
    }

    public void Add(T entity)
    {
        // EF generates the id on insert (gen_random_uuid); the fake must do
        // the same, or every entity would share Guid.Empty as its id.
        var idProperty = typeof(T).GetProperty("Id")!;
        if ((Guid)idProperty.GetValue(entity)! == Guid.Empty)
        {
            idProperty.GetSetMethod(nonPublic: true)!.Invoke(entity, new object[] { Guid.NewGuid() });
        }

        Rows.Add(entity);
    }
    public void Remove(T entity) => Rows.Remove(entity);
}

public sealed class FakePriceListRepository : FakeRepository<PriceList>, IPriceListRepository
{
    public Task<PriceList?> GetActiveForStoreAsync(Guid? storeId, DateOnly date, CancellationToken ct = default)
    {
        var storeList = storeId.HasValue
            ? Rows.FirstOrDefault(p => p.Scope == PriceList.Store && p.StoreId == storeId.Value && p.Status == "ACTIVE"
                && (p.EffectiveFrom == null || p.EffectiveFrom <= date)
                && (p.EffectiveTo == null || p.EffectiveTo >= date))
            : null;
        if (storeList is not null) return Task.FromResult<PriceList?>(storeList);
        return Task.FromResult(Rows
            .Where(p => p.Scope == PriceList.Central && p.Status == "ACTIVE"
                && (p.EffectiveFrom == null || p.EffectiveFrom <= date)
                && (p.EffectiveTo == null || p.EffectiveTo >= date))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefault());
    }
}

public sealed class FakePriceListItemRepository : FakeRepository<PriceListItem>, IPriceListItemRepository
{
    public Task<PriceListItem?> GetCurrentAsync(Guid priceListId, Guid skuId, DateOnly date, CancellationToken ct = default) =>
        Task.FromResult(Rows
            .Where(i => i.PriceListId == priceListId && i.SkuId == skuId
                && i.ValidFrom <= date && (i.ValidTo == null || i.ValidTo >= date))
            .OrderByDescending(i => i.ValidFrom)
            .FirstOrDefault());

    public Task<PriceListItem?> GetLatestAsync(Guid priceListId, Guid skuId, CancellationToken ct = default) =>
        Task.FromResult(Rows
            .Where(i => i.PriceListId == priceListId && i.SkuId == skuId)
            .OrderByDescending(i => i.ValidFrom)
            .FirstOrDefault());
}

public sealed class FakeDiscountRuleRepository : FakeRepository<DiscountRule>, IDiscountRuleRepository
{
}

public sealed class FakePromotionRepository : FakeRepository<Promotion>, IPromotionRepository
{
    public Task<IReadOnlyList<Promotion>> ListActiveOnAsync(DateTimeOffset at, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Promotion>>(Rows
            .Where(p => p.Status == "ACTIVE"
                && (p.StartsAt == null || p.StartsAt <= at)
                && (p.EndsAt == null || p.EndsAt >= at))
            .ToList());
}

public sealed class FakePromotionSkuRepository : FakeRepository<PromotionSku>, IPromotionSkuRepository
{
    public Task<IReadOnlyList<PromotionSku>> ListForSkuAsync(Guid skuId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PromotionSku>>(Rows.Where(s => s.SkuId == skuId).ToList());
}

public sealed class FakePriceChangeRequestRepository : FakeRepository<PriceChangeRequest>, IPriceChangeRequestRepository
{
}

public sealed class FakePriceHistoryRepository : FakeRepository<PriceHistory>, IPriceHistoryRepository
{
}

public sealed class FakeInboxStore : IInboxStore
{
    public HashSet<string> Recorded { get; } = new();

    public Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default) =>
        Task.FromResult(Recorded.Add(eventId));
}
