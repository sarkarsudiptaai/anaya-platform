using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>
/// The single price a till or an order should charge right now: store list
/// beats central list, then the largest active promotion discount on the SKU.
/// Read-only — it never changes a price and it is deliberately NOT cached:
/// a price changed a minute ago is the price charged now.
/// </summary>
public sealed class GetEffectivePriceHandler(
    IPriceListRepository lists, IPriceListItemRepository items,
    IPromotionRepository promotions, IPromotionSkuRepository promotionSkus)
    : IRequestHandler<GetEffectivePriceQuery, Result<EffectivePriceResponse>>
{
    public async Task<Result<EffectivePriceResponse>> Handle(GetEffectivePriceQuery query, CancellationToken ct)
    {
        var asOf = query.AsOf ?? DateOnly.FromDateTime(DateTime.UtcNow);

        var list = await lists.GetActiveForStoreAsync(query.StoreId, asOf, ct);
        if (list is null)
        {
            return Result<EffectivePriceResponse>.Failure(
                Errors.NotFound("No ACTIVE price list covers this store on this date."));
        }

        var item = await items.GetCurrentAsync(list.Id, query.SkuId, asOf, ct);
        if (item is null || item.SellingPrice is null)
        {
            return Result<EffectivePriceResponse>.Failure(
                Errors.NotFound("This SKU has no selling price in the active price list."));
        }

        var now = DateTimeOffset.UtcNow;
        var activePromotions = await promotions.ListActiveOnAsync(now, ct);
        var skuLinks = await promotionSkus.ListForSkuAsync(query.SkuId, ct);
        var activeIds = activePromotions.Select(p => p.Id).ToHashSet();
        var eligible = skuLinks.Where(s => activeIds.Contains(s.PromotionId)).ToList();
        var discounts = eligible
            .Select(s => (PromotionCode: activePromotions.Single(p => p.Id == s.PromotionId).Code,
                          DiscountAmount: s.DiscountOn(item.SellingPrice.Value)))
            .ToList();
        var discount = EffectivePriceCalculator.Calculate(item.SellingPrice.Value, discounts);
        var promotion = discount.AppliedPromotionCode is null
            ? null
            : activePromotions.Single(p => p.Code == discount.AppliedPromotionCode);

        return Result<EffectivePriceResponse>.Success(new EffectivePriceResponse(
            query.SkuId, list.Id, list.Code, item.Mrp, item.SellingPrice.Value,
            discount.DiscountAmount, discount.FinalPrice,
            promotion?.Code, asOf));
    }
}
