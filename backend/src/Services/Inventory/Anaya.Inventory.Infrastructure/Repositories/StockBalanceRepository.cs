using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>
/// Aggregate repository for StockBalances. The (SKU, store) lookup is the hot
/// path for every stock check and posting — a plain indexed equality query,
/// tenant filter applied by the DbContext. Tracked rows are checked first:
/// a balance created earlier in the same transaction (e.g. L6 posts a
/// return in, creating the balance, then quarantines on it) is not in the
/// database yet, so a query alone would miss it and a second balance row
/// would be created for the same (SKU, store).
/// </summary>
public sealed class StockBalanceRepository : EfRepository<StockBalance>, IStockBalanceRepository
{
    public StockBalanceRepository(InventoryDbContext db)
        : base(db)
    {
    }

    public async Task<StockBalance?> GetBySkuStoreAsync(Guid skuId, Guid storeId, CancellationToken ct = default)
    {
        var tracked = Set.Local.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId);
        if (tracked is not null)
        {
            return tracked;
        }

        return await Set.FirstOrDefaultAsync(b => b.SkuId == skuId && b.StoreId == storeId, ct);
    }

    /// <summary>
    /// Consumer path: the ambient tenant filter is bypassed (a background
    /// worker has no HTTP request, so the provider falls back to the
    /// configured default tenant) and the given tenant is filtered
    /// explicitly — otherwise a consumer would silently post into the wrong
    /// tenant. The event consumers use this method.
    /// </summary>
    public async Task<StockBalance?> GetBySkuStoreForTenantAsync(Guid tenantId, Guid skuId, Guid storeId,
        CancellationToken ct = default)
    {
        var tracked = Set.Local.FirstOrDefault(
            b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId);
        if (tracked is not null)
        {
            return tracked;
        }

        return await Set.IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId, ct);
    }
}
