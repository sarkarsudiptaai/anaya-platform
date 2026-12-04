using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>One product price inside one price list, with the dates it is valid for.</summary>
public sealed class PriceListItem : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PriceListId { get; private set; }
    public Guid SkuId { get; private set; }
    public decimal? Mrp { get; private set; }
    public decimal? SellingPrice { get; private set; }
    public DateOnly ValidFrom { get; private set; }
    public DateOnly? ValidTo { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PriceListItem()
    {
            }

    private PriceListItem(Guid priceListId, Guid skuId, decimal? mrp, decimal? sellingPrice,
        DateOnly validFrom, DateOnly? validTo)
    {
        Id = Guid.NewGuid();
        PriceListId = priceListId;
        SkuId = skuId;
        Mrp = mrp;
        SellingPrice = sellingPrice;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public static Result<PriceListItem> Create(Guid priceListId, Guid skuId, decimal? mrp,
        decimal? sellingPrice, DateOnly validFrom, DateOnly? validTo)
    {
        var check = Validate(priceListId, skuId, mrp, sellingPrice, validFrom, validTo);
        if (check.IsFailure)
        {
            return Result<PriceListItem>.Failure(check.Error!);
        }

        return Result<PriceListItem>.Success(new PriceListItem(priceListId, skuId, mrp,
            sellingPrice, validFrom, validTo));
    }

    public Result UpdatePrice(decimal? mrp, decimal? sellingPrice, DateOnly? validTo)
    {
        var check = Validate(PriceListId, SkuId, mrp, sellingPrice, ValidFrom, validTo);
        if (check.IsFailure)
        {
            return check;
        }

        Mrp = mrp;
        SellingPrice = sellingPrice;
        ValidTo = validTo;
        return Result.Success();
    }

    public bool IsValidOn(DateOnly date) =>
        ValidFrom <= date && (ValidTo is null || ValidTo >= date);

    private static Result Validate(Guid priceListId, Guid skuId, decimal? mrp,
        decimal? sellingPrice, DateOnly validFrom, DateOnly? validTo)
    {
        if (priceListId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("PriceListId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("SkuId is required."));
        }

        if (sellingPrice is null or <= 0)
        {
            return Result.Failure(Errors.Validation("Selling price must be greater than zero."));
        }

        if (mrp is <= 0)
        {
            return Result.Failure(Errors.Validation("MRP must be greater than zero when given."));
        }

        if (mrp.HasValue && sellingPrice.HasValue && mrp < sellingPrice)
        {
            return Result.Failure(Errors.Validation("Selling price must not exceed MRP."));
        }

        if (validTo.HasValue && validTo < validFrom)
        {
            return Result.Failure(Errors.Validation("ValidTo must not be before ValidFrom."));
        }

        return Result.Success();
    }
}
