using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>
/// A permanent record of every price change; rows are never edited or deleted.
/// Written whenever a price is set directly or an approved change is applied.
/// </summary>
public sealed class PriceHistory : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid? PriceListId { get; private set; }
    public decimal? OldPrice { get; private set; }
    public decimal? NewPrice { get; private set; }
    public Guid? ChangedBy { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private PriceHistory()
    {
            }

    private PriceHistory(Guid skuId, Guid? priceListId, decimal? oldPrice, decimal? newPrice,
        Guid? changedBy, string? reason)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        PriceListId = priceListId;
        OldPrice = oldPrice;
        NewPrice = newPrice;
        ChangedBy = changedBy;
        Reason = reason;
    }

    public static Result<PriceHistory> Create(Guid skuId, Guid? priceListId, decimal? oldPrice,
        decimal? newPrice, Guid? changedBy, string? reason)
    {
        if (skuId == Guid.Empty)
        {
            return Result<PriceHistory>.Failure(Errors.Validation("SkuId is required."));
        }

        if (newPrice is <= 0)
        {
            return Result<PriceHistory>.Failure(Errors.Validation("New price must be greater than zero when given."));
        }

        return Result<PriceHistory>.Success(new PriceHistory(skuId, priceListId, oldPrice, newPrice,
            changedBy, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()));
    }
}
