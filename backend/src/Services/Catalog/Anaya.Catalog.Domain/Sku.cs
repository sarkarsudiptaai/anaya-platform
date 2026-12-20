using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>One sellable or makeable product, bought finished or made in house.</summary>
public sealed class Sku : IAuditable
{
    public const string Make = "MAKE";
    public const string Buy = "BUY";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string SkuCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public Guid CategoryId { get; private set; }
    public Guid? BrandId { get; private set; }
    public Guid BaseUomId { get; private set; }
    public string MakeOrBuy { get; private set; } = Buy;
    public string? HsnCode { get; private set; }
    public string? Barcode { get; private set; }
    /// <summary>Short PLU key for weighed/loose items (S-E2.13); unique per tenant when set.</summary>
    public string? PluCode { get; private set; }
    public bool IsActive { get; private set; } = true;
    /// <summary>Slice 11 lifecycle (S-E9.17): ACTIVE | DISCONTINUED | DRAFT.
    /// Discontinued = unsellable but returnable (history/returns still work).</summary>
    public string LifecycleStatus { get; private set; } = "ACTIVE";
    public bool IsSellable => IsActive && LifecycleStatus == "ACTIVE";
    public bool IsReturnable => true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Sku()
    {
    }

    private Sku(string skuCode, string name, Guid categoryId, Guid? brandId, Guid baseUomId,
        string makeOrBuy, string? hsnCode, string? barcode, string? pluCode = null)
    {
        Id = Guid.NewGuid();
        SkuCode = skuCode;
        Name = name;
        CategoryId = categoryId;
        BrandId = brandId;
        BaseUomId = baseUomId;
        MakeOrBuy = makeOrBuy;
        HsnCode = hsnCode;
        Barcode = barcode;
        PluCode = pluCode;
    }

    public static Result<Sku> Create(string skuCode, string name, Guid categoryId, Guid? brandId,
        Guid baseUomId, string makeOrBuy, string? hsnCode, string? barcode, string? pluCode = null)
    {
        if (string.IsNullOrWhiteSpace(skuCode))
        {
            return Result<Sku>.Failure(Errors.Validation("SKU code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Sku>.Failure(Errors.Validation("SKU name is required."));
        }

        var normalized = NormalizeMakeOrBuy(makeOrBuy);
        if (normalized is null)
        {
            return Result<Sku>.Failure(Errors.Validation("MakeOrBuy must be MAKE or BUY."));
        }

        if (categoryId == Guid.Empty)
        {
            return Result<Sku>.Failure(Errors.Validation("CategoryId is required."));
        }

        if (baseUomId == Guid.Empty)
        {
            return Result<Sku>.Failure(Errors.Validation("BaseUomId is required."));
        }

        return Result<Sku>.Success(new Sku(skuCode.Trim(), name.Trim(), categoryId, brandId,
            baseUomId, normalized, BlankToNull(hsnCode), BlankToNull(barcode), BlankToNull(pluCode)));
    }

    public Result Update(string name, Guid categoryId, Guid? brandId, Guid baseUomId,
        string makeOrBuy, string? hsnCode, string? barcode, string? pluCode = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("SKU name is required."));
        }

        var normalized = NormalizeMakeOrBuy(makeOrBuy);
        if (normalized is null)
        {
            return Result.Failure(Errors.Validation("MakeOrBuy must be MAKE or BUY."));
        }

        if (categoryId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("CategoryId is required."));
        }

        if (baseUomId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("BaseUomId is required."));
        }

        Name = name.Trim();
        CategoryId = categoryId;
        BrandId = brandId;
        BaseUomId = baseUomId;
        MakeOrBuy = normalized;
        HsnCode = BlankToNull(hsnCode);
        Barcode = BlankToNull(barcode);
        PluCode = BlankToNull(pluCode);
        return Result.Success();
    }

    /// <summary>Deactivation is a state change, not a delete: history and ledger rows keep pointing at the SKU.</summary>
    public void Deactivate()
    {
        IsActive = false;
    }

    public Result SetLifecycle(string status)
    {
        var normalized = (status ?? "").Trim().ToUpperInvariant();
        if (normalized is not ("ACTIVE" or "DISCONTINUED" or "DRAFT"))
            return Result.Failure(Errors.Validation("LifecycleStatus must be ACTIVE, DISCONTINUED or DRAFT."));
        LifecycleStatus = normalized;
        IsActive = normalized == "ACTIVE";
        return Result.Success();
    }

    private static string? NormalizeMakeOrBuy(string value)
    {
        var upper = value.Trim().ToUpperInvariant();
        return upper is Make or Buy ? upper : null;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
