using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// Which SKUs are listed at which store, and from when. A listing is a
/// recorded decision: a SKU is LISTED or DELISTED at a store, effective
/// from a date. Delisting is a status change, not a delete — a LISTED
/// assortment is never deleted outright, so a live listing cannot vanish
/// silently.
/// </summary>
public sealed class Assortment : IAuditable
{
    public const string Listed = "LISTED";
    public const string Delisted = "DELISTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public Guid SkuId { get; private set; }
    public string Status { get; private set; } = Listed;
    public DateOnly EffectiveFrom { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Assortment()
    {
    }

    private Assortment(Guid storeId, Guid skuId, DateOnly effectiveFrom)
    {
        Id = Guid.NewGuid();
        StoreId = storeId;
        SkuId = skuId;
        EffectiveFrom = effectiveFrom;
    }

    public static Result<Assortment> Create(Guid storeId, Guid skuId,
        DateOnly effectiveFrom)
    {
        if (storeId == Guid.Empty)
        {
            return Result<Assortment>.Failure(Errors.Validation("StoreId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<Assortment>.Failure(Errors.Validation("SkuId is required."));
        }

        return Result<Assortment>.Success(new Assortment(storeId, skuId, effectiveFrom));
    }

    /// <summary>Changes the date the listing takes effect from.</summary>
    public Result UpdateEffectiveFrom(DateOnly effectiveFrom)
    {
        EffectiveFrom = effectiveFrom;
        return Result.Success();
    }

    /// <summary>Takes the SKU off the store's list.</summary>
    public Result Delist()
    {
        if (Status != Listed)
        {
            return Result.Failure(Errors.Validation(
                "Only a LISTED assortment can be delisted."));
        }

        Status = Delisted;
        return Result.Success();
    }

    /// <summary>Puts the SKU back on the store's list.</summary>
    public Result Relist()
    {
        if (Status != Delisted)
        {
            return Result.Failure(Errors.Validation(
                "Only a DELISTED assortment can be relisted."));
        }

        Status = Listed;
        return Result.Success();
    }
}
