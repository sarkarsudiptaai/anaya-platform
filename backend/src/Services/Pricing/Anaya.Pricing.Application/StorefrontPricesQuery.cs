using Anaya.Pricing.Application.Cqrs;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>
/// Storefront effective prices (C6/G2). Reuses the exact staff effective-
/// price logic (store list beats central, largest active promotion) per SKU
/// so the storefront can never quote a different price from the till.
/// A SKU with no effective price returns price/mrp null — never invented.
/// TaxRatePercent is null: Pricing owns no tax rate (HSN/GST lives in
/// Catalog) and a rate is never guessed here. PriceIncludesTax is true per
/// the adopted Slice 6 money-authority rule: selling prices are
/// tax-inclusive (Indian MRP retail).
/// </summary>
public sealed record StorefrontPriceResponse(
    Guid SkuId, decimal? Price, decimal? Mrp, string Currency,
    decimal? TaxRatePercent, bool PriceIncludesTax);

public sealed record ListStorefrontPricesQuery(Guid StoreId, IReadOnlyList<Guid> SkuIds)
    : IQuery<IReadOnlyList<StorefrontPriceResponse>>;

public sealed class ListStorefrontPricesQueryHandler(ISender sender)
    : IRequestHandler<ListStorefrontPricesQuery, Result<IReadOnlyList<StorefrontPriceResponse>>>
{
    public async Task<Result<IReadOnlyList<StorefrontPriceResponse>>> Handle(
        ListStorefrontPricesQuery query, CancellationToken ct)
    {
        var results = new List<StorefrontPriceResponse>(query.SkuIds.Count);
        foreach (var skuId in query.SkuIds)
        {
            var effective = await sender.Send(
                new GetEffectivePriceQuery(skuId, query.StoreId, null), ct);
            results.Add(effective.IsSuccess
                ? new StorefrontPriceResponse(skuId, effective.Value!.FinalPrice,
                    effective.Value.Mrp, "INR", null, true)
                : new StorefrontPriceResponse(skuId, null, null, "INR", null, true));
        }

        return Result<IReadOnlyList<StorefrontPriceResponse>>.Success(results);
    }
}
