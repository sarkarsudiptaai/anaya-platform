using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application;

/// <summary>
/// Storefront public read projection (C6 gap G2, Babi approved 2026-12-21).
/// Narrow, read-only, no cost/internal fields ever leave through these DTOs.
/// Tenant scope comes from the tenant query filter, which the controller
/// pins explicitly from the validated tenantId query parameter (never from
/// staff claims). "Listed" as data allows today: SKU IsActive and lifecycle
/// ACTIVE. There is no per-store assortment in Catalog (assortment lives in
/// the POS master pack), so storeId is validated at the edge but does not
/// filter here — documented in STOREFRONT_EXIT_CHECK.md.
/// </summary>
public sealed record StorefrontCategoryResponse(Guid Id, string Name, Guid? ParentId, int SortOrder);

public sealed record StorefrontProductResponse(
    Guid Id, string SkuCode, string Name, string? BrandName, Guid CategoryId,
    string? CategoryName, string? UnitLabel, string? ImageUrl,
    string? Description, string? Barcode);

public sealed record StorefrontProductsPage(
    IReadOnlyList<StorefrontProductResponse> Items, int Page, int PageSize, long Total);

public sealed record ListStorefrontCategoriesQuery : IQuery<IReadOnlyList<StorefrontCategoryResponse>>;

public sealed record ListStorefrontProductsQuery(
    Guid? CategoryId, string? Search, int Page, int PageSize)
    : IQuery<StorefrontProductsPage>;

public sealed record GetStorefrontProductQuery(Guid Id) : IQuery<StorefrontProductResponse>;

public sealed class ListStorefrontCategoriesQueryHandler(ICatalogDbContext db)
    : IRequestHandler<ListStorefrontCategoriesQuery, Result<IReadOnlyList<StorefrontCategoryResponse>>>
{
    public async Task<Result<IReadOnlyList<StorefrontCategoryResponse>>> Handle(
        ListStorefrontCategoriesQuery query, CancellationToken ct)
    {
        // Category has no sort-order column today: SortOrder is 0 for all and
        // ordering is by name (documented; additive column later if needed).
        var categories = await db.Categories.AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new StorefrontCategoryResponse(c.Id, c.Name, c.ParentId, 0))
            .ToListAsync(ct);
        return Result<IReadOnlyList<StorefrontCategoryResponse>>.Success(categories);
    }
}

public sealed class ListStorefrontProductsQueryHandler(ICatalogDbContext db)
    : IRequestHandler<ListStorefrontProductsQuery, Result<StorefrontProductsPage>>
{
    public async Task<Result<StorefrontProductsPage>> Handle(
        ListStorefrontProductsQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);
        var skus = Listed(db);
        if (query.CategoryId.HasValue)
        {
            skus = skus.Where(s => s.CategoryId == query.CategoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var q = query.Search.Trim().ToLowerInvariant();
            skus = skus.Where(s => s.Name.ToLower().Contains(q)
                || s.SkuCode.ToLower().Contains(q)
                || (s.Barcode != null && s.Barcode.ToLower().Contains(q)));
        }

        var total = await skus.CountAsync(ct);
        var pageSkus = await skus.OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = await StorefrontProductProjector.ProjectAsync(db, pageSkus, ct);
        return Result<StorefrontProductsPage>.Success(
            new StorefrontProductsPage(items, page, pageSize, total));
    }

    internal static IQueryable<Sku> Listed(ICatalogDbContext db) =>
        db.Skus.AsNoTracking().Where(s => s.IsActive && s.LifecycleStatus == "ACTIVE");
}

public sealed class GetStorefrontProductQueryHandler(ICatalogDbContext db)
    : IRequestHandler<GetStorefrontProductQuery, Result<StorefrontProductResponse>>
{
    public async Task<Result<StorefrontProductResponse>> Handle(
        GetStorefrontProductQuery query, CancellationToken ct)
    {
        var sku = await ListStorefrontProductsQueryHandler.Listed(db)
            .FirstOrDefaultAsync(s => s.Id == query.Id, ct);
        if (sku is null)
        {
            return Result<StorefrontProductResponse>.Failure(Errors.NotFound("Product"));
        }

        var items = await StorefrontProductProjector.ProjectAsync(db, [sku], ct);
        return Result<StorefrontProductResponse>.Success(items[0]);
    }
}

internal static class StorefrontProductProjector
{
    public static async Task<IReadOnlyList<StorefrontProductResponse>> ProjectAsync(
        ICatalogDbContext db, IReadOnlyList<Sku> skus, CancellationToken ct)
    {
        if (skus.Count == 0)
        {
            return [];
        }

        var categoryIds = skus.Select(s => s.CategoryId).Distinct().ToList();
        var brandIds = skus.Where(s => s.BrandId.HasValue)
            .Select(s => s.BrandId!.Value).Distinct().ToList();
        var uomIds = skus.Select(s => s.BaseUomId).Distinct().ToList();
        var skuIds = skus.Select(s => s.Id).ToList();

        var categories = await db.Categories.AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var brands = await db.Brands.AsNoTracking()
            .Where(b => brandIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var uoms = await db.Uoms.AsNoTracking()
            .Where(u => uomIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var media = await db.SkuMedias.AsNoTracking()
            .Where(m => skuIds.Contains(m.SkuId) && m.MediaType == "IMAGE")
            .OrderByDescending(m => m.IsPrimary).ThenBy(m => m.SortOrder)
            .ToListAsync(ct);
        var imageBySku = media.GroupBy(m => m.SkuId)
            .ToDictionary(g => g.Key, g => g.First().Url);

        // Description: Sku carries no description column today — null, never invented.
        return skus.Select(s => new StorefrontProductResponse(
            s.Id, s.SkuCode, s.Name,
            s.BrandId.HasValue && brands.TryGetValue(s.BrandId.Value, out var brand) ? brand : null,
            s.CategoryId,
            categories.TryGetValue(s.CategoryId, out var category) ? category : null,
            uoms.TryGetValue(s.BaseUomId, out var unit) ? unit : null,
            imageBySku.TryGetValue(s.Id, out var image) ? image : null,
            null, s.Barcode)).ToList();
    }
}

/// <summary>
/// Storefront tax rates (C7 checkout authority). Per SKU: listed flag
/// (active + lifecycle ACTIVE, same rule as product reads), HSN code and
/// the GST rate resolved by the exact staff TaxRateResolver chain
/// (tenant override -> slab -> global HSN master). Unknown HSN/rate is
/// taxRatePercent null — never a guessed 0% — so checkout fails closed.
/// Cess is reported separately; checkout rejects cess-bearing lines
/// explicitly rather than silently dropping the cess.
/// </summary>
public sealed record StorefrontTaxRateResponse(
    Guid SkuId, bool Listed, string? HsnCode,
    decimal? TaxRatePercent, decimal CessRatePercent);

public sealed record ListStorefrontTaxRatesQuery(IReadOnlyList<Guid> SkuIds)
    : IQuery<IReadOnlyList<StorefrontTaxRateResponse>>;

public sealed class ListStorefrontTaxRatesQueryHandler(ICatalogDbContext db)
    : IRequestHandler<ListStorefrontTaxRatesQuery,
        Result<IReadOnlyList<StorefrontTaxRateResponse>>>
{
    public async Task<Result<IReadOnlyList<StorefrontTaxRateResponse>>> Handle(
        ListStorefrontTaxRatesQuery query, CancellationToken ct)
    {
        var skuIds = query.SkuIds.ToList();
        var skus = await db.Skus.AsNoTracking()
            .Where(s => skuIds.Contains(s.Id)).ToListAsync(ct);
        var bySku = skus.ToDictionary(s => s.Id);
        var on = DateOnly.FromDateTime(DateTime.UtcNow);
        // Rate masters loaded once for the whole batch (small tables).
        var overrides = await db.HsnTenantRates.AsNoTracking().ToListAsync(ct);
        var slabs = await db.TaxSlabs.AsNoTracking().ToListAsync(ct);
        var masters = await db.HsnMasters.AsNoTracking().ToListAsync(ct);

        var results = query.SkuIds.Select(skuId =>
        {
            if (!bySku.TryGetValue(skuId, out var sku) || !sku.IsSellable)
            {
                return new StorefrontTaxRateResponse(skuId, false, null, null, 0m);
            }

            if (string.IsNullOrWhiteSpace(sku.HsnCode))
            {
                return new StorefrontTaxRateResponse(skuId, true, null, null, 0m);
            }

            var global = masters.FirstOrDefault(h => string.Equals(
                h.HsnCode, sku.HsnCode, StringComparison.OrdinalIgnoreCase));
            var resolved = TaxRateResolver.Resolve(
                sku.HsnCode, on, overrides, slabs, global);
            return resolved.IsSuccess
                ? new StorefrontTaxRateResponse(skuId, true, sku.HsnCode,
                    resolved.Value!.GstRate, resolved.Value.CessRate)
                : new StorefrontTaxRateResponse(skuId, true, sku.HsnCode, null, 0m);
        }).ToList();
        return Result<IReadOnlyList<StorefrontTaxRateResponse>>.Success(results);
    }
}
