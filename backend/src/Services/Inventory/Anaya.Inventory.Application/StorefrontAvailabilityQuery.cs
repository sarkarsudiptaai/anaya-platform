using Anaya.Inventory.Application.Cqrs;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application;

/// <summary>
/// Storefront availability (C6/G2). ATP only — the governed formula
/// Physical − Reserved − Allocated − Quarantined (StockBalance.Available);
/// no physical/reserved breakdown ever leaves through this DTO. A SKU with
/// no balance row at the store is ATP 0 / OUT_OF_STOCK, not a 404.
/// </summary>
public sealed record StorefrontAvailabilityResponse(
    Guid SkuId, decimal Atp, bool InStock, string Status);

public sealed record ListStorefrontAvailabilityQuery(Guid StoreId, IReadOnlyList<Guid> SkuIds)
    : IQuery<IReadOnlyList<StorefrontAvailabilityResponse>>;

public sealed class ListStorefrontAvailabilityQueryHandler(IInventoryDbContext db)
    : IRequestHandler<ListStorefrontAvailabilityQuery,
        Result<IReadOnlyList<StorefrontAvailabilityResponse>>>
{
    public async Task<Result<IReadOnlyList<StorefrontAvailabilityResponse>>> Handle(
        ListStorefrontAvailabilityQuery query, CancellationToken ct)
    {
        var skuIds = query.SkuIds.ToList();
        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => b.StoreId == query.StoreId && skuIds.Contains(b.SkuId))
            .ToListAsync(ct);
        var bySku = balances.ToDictionary(b => b.SkuId);
        var results = query.SkuIds.Select(skuId =>
        {
            var atp = bySku.TryGetValue(skuId, out var balance)
                ? Math.Max(0m, balance.Available())
                : 0m;
            return new StorefrontAvailabilityResponse(
                skuId, atp, atp > 0, atp > 0 ? "IN_STOCK" : "OUT_OF_STOCK");
        }).ToList();
        return Result<IReadOnlyList<StorefrontAvailabilityResponse>>.Success(results);
    }
}
