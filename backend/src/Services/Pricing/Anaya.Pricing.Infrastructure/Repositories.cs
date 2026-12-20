using System.Linq.Expressions;
using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pricing.Infrastructure;

/// <summary>
/// EF Core repository implementations. Queries are tracked by default —
///
/// handlers mutate the loaded entities and save through the unit of work.
/// <c>ListAsync</c> orders by CreatedAt, then Id (Identity's shape). One
/// transaction boundary: repositories never call SaveChanges.
/// </summary>
public class EfRepository<T>(PricingDbContext context) : IRepository<T> where T : class
{
    protected PricingDbContext Context => context;
    protected DbSet<T> Set => context.Set<T>();

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => Set.FindAsync(new object[] { id }, ct).AsTask();

    public Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
        => Set.AnyAsync(predicate, ct);

    public async Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate,
        PaginationParams paging, CancellationToken ct = default)
    {
        var query = Set.AsQueryable();
        if (predicate is not null) query = query.Where(predicate);
        query = query.OrderBy(e => EF.Property<DateTimeOffset>(e, "CreatedAt"))
            .ThenBy(e => EF.Property<Guid>(e, "Id"));
        var total = await query.CountAsync(ct);
        var items = await query.Skip((paging.Page - 1) * paging.PageSize)
            .Take(paging.PageSize).ToListAsync(ct);
        return new PagedResult<T>(items, paging.Page, paging.PageSize, total);
    }

    public void Add(T entity) => Set.Add(entity);
    public void Remove(T entity) => Set.Remove(entity);
}

public sealed class EfPriceListRepository(PricingDbContext context) : EfRepository<PriceList>(context), IPriceListRepository
{
    public async Task<PriceList?> GetActiveForStoreAsync(Guid? storeId, DateOnly date, CancellationToken ct = default)
    {
        if (storeId is not null)
        {
            var store = await Set.FirstOrDefaultAsync(p =>
                p.Scope == "STORE" && p.StoreId == storeId && p.Status == "ACTIVE"
                && (p.EffectiveFrom == null || p.EffectiveFrom <= date)
                && (p.EffectiveTo == null || p.EffectiveTo >= date), ct);
            if (store is not null) return store;
        }

        return await Set.FirstOrDefaultAsync(p =>
            p.Scope == "CENTRAL" && p.Status == "ACTIVE"
            && (p.EffectiveFrom == null || p.EffectiveFrom <= date)
            && (p.EffectiveTo == null || p.EffectiveTo >= date), ct);
    }
}

public sealed class EfPriceListItemRepository(PricingDbContext context) : EfRepository<PriceListItem>(context), IPriceListItemRepository
{
    public Task<PriceListItem?> GetCurrentAsync(Guid priceListId, Guid skuId, DateOnly date, CancellationToken ct = default)
        => Set.FirstOrDefaultAsync(i =>
            i.PriceListId == priceListId && i.SkuId == skuId
            && i.ValidFrom <= date && (i.ValidTo == null || i.ValidTo >= date), ct);

    public Task<PriceListItem?> GetLatestAsync(Guid priceListId, Guid skuId, CancellationToken ct = default)
        => Set.Where(i => i.PriceListId == priceListId && i.SkuId == skuId)
            .OrderByDescending(i => i.CreatedAt).FirstOrDefaultAsync(ct);
}

public sealed class EfDiscountRuleRepository(PricingDbContext context) : EfRepository<DiscountRule>(context), IDiscountRuleRepository
{
}

public sealed class EfPromotionRepository(PricingDbContext context) : EfRepository<Promotion>(context), IPromotionRepository
{
    public Task<IReadOnlyList<Promotion>> ListActiveOnAsync(DateTimeOffset at, CancellationToken ct = default)
        => Set.Where(p => p.Status == "ACTIVE"
            && (p.StartsAt == null || p.StartsAt <= at)
            && (p.EndsAt == null || p.EndsAt >= at))
            .ToListAsync(ct)
            .ContinueWith(t => (IReadOnlyList<Promotion>)t.Result, ct);
}

public sealed class EfPromotionSkuRepository(PricingDbContext context) : EfRepository<PromotionSku>(context), IPromotionSkuRepository
{
    public Task<IReadOnlyList<PromotionSku>> ListForSkuAsync(Guid skuId, CancellationToken ct = default)
        => Set.Where(s => s.SkuId == skuId)
            .ToListAsync(ct)
            .ContinueWith(t => (IReadOnlyList<PromotionSku>)t.Result, ct);
}

public sealed class EfPriceChangeRequestRepository(PricingDbContext context) : EfRepository<PriceChangeRequest>(context), IPriceChangeRequestRepository
{
}

public sealed class EfPriceHistoryRepository(PricingDbContext context) : EfRepository<PriceHistory>(context), IPriceHistoryRepository
{
}

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c>. Returns false when the
/// event id was already recorded, so a redelivered CatalogSkuCreated is a
/// no-op. Uses the same DbContext as the handlers, so the inbox row and the
/// caller's changes commit in one transaction — the caller saves, not this.
/// </summary>
public sealed class EfInboxStore(PricingDbContext context) : IInboxStore
{
    public async Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default)
    {
        var existing = await context.InboxEvents
            .FirstOrDefaultAsync(e => e.EventId == eventId, ct);
        if (existing is not null) return false;

        context.InboxEvents.Add(new InboxEvent
        {
            EventId = eventId,
            TenantId = tenantId,
            ReceivedAt = DateTimeOffset.UtcNow,
            ProcessedAt = DateTimeOffset.UtcNow,
            Status = "PROCESSED",
        });
        return true;
    }
}

public sealed class EfPricingRuleRepository(PricingDbContext context) : EfRepository<PricingRule>(context), IPricingRuleRepository
{
    public async Task<IReadOnlyList<PricingRule>> ListAllAsync(CancellationToken ct = default)
        => await Set.OrderBy(r => r.Priority).ThenBy(r => r.Code).ToListAsync(ct);
}
