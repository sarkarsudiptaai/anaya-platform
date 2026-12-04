using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>Which products a promotion applies to, and the discount on each.</summary>
public sealed class PromotionSku : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PromotionId { get; private set; }
    public Guid SkuId { get; private set; }
    public string DiscountType { get; private set; } = DiscountRule.Percent;
    public decimal Value { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private PromotionSku()
    {
            }

    private PromotionSku(Guid promotionId, Guid skuId, string discountType, decimal value)
    {
        Id = Guid.NewGuid();
        PromotionId = promotionId;
        SkuId = skuId;
        DiscountType = discountType;
        Value = value;
    }

    public static Result<PromotionSku> Create(Guid promotionId, Guid skuId, string discountType, decimal value)
    {
        if (promotionId == Guid.Empty)
        {
            return Result<PromotionSku>.Failure(Errors.Validation("PromotionId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<PromotionSku>.Failure(Errors.Validation("SkuId is required."));
        }

        var check = DiscountRule.ValidateValue(discountType, value, null);
        if (check.IsFailure)
        {
            return Result<PromotionSku>.Failure(check.Error!);
        }

        return Result<PromotionSku>.Success(new PromotionSku(promotionId, skuId,
            discountType.Trim().ToUpperInvariant(), value));
    }

    /// <summary>Discount on a selling price. Never negative, never more than the price.</summary>
    public decimal DiscountOn(decimal sellingPrice)
    {
        var discount = DiscountType == DiscountRule.Percent
            ? sellingPrice * Value / 100m
            : Value;
        return discount < 0 ? 0 : discount > sellingPrice ? sellingPrice : discount;
    }
}
