using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Application;

/// <summary>
/// Pure domain service: given a selling price and the active promotion
/// discounts for the SKU, pick the single largest discount and floor the
/// result at zero. Only one promotion applies to a line — stacking is a
/// future business decision, not something to invent here.
/// </summary>
public static class EffectivePriceCalculator
{
    public static (decimal DiscountAmount, decimal FinalPrice, string? AppliedPromotionCode) Calculate(
        decimal sellingPrice, IReadOnlyList<(string PromotionCode, decimal DiscountAmount)> promotionDiscounts)
    {
        if (promotionDiscounts.Count == 0)
        {
            return (0m, sellingPrice, null);
        }

        var best = promotionDiscounts.MaxBy(d => d.DiscountAmount);
        var discount = best.DiscountAmount < 0 ? 0 : best.DiscountAmount > sellingPrice ? sellingPrice : best.DiscountAmount;
        return (discount, sellingPrice - discount, best.PromotionCode);
    }
}
