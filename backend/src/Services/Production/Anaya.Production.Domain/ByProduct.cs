using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// A by-product made alongside the main finished product, with what happens to
/// it: RESTOCK (it goes back into saleable stock), SCRAP (it is disposed of),
/// or RETURN (it goes back to the supplier). Recorded against the work order
/// that produced it.
/// </summary>
public sealed class ByProduct : IAuditable
{
    public const string Restock = "RESTOCK";
    public const string Scrap = "SCRAP";
    public const string Return = "RETURN";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WoId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public string Disposal { get; private set; } = Restock;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ByProduct()
    {
    }

    private ByProduct(Guid woId, Guid skuId, decimal qty, string disposal)
    {
        Id = Guid.NewGuid();
        WoId = woId;
        SkuId = skuId;
        Qty = qty;
        Disposal = disposal;
    }

    public static Result<ByProduct> Create(Guid woId, Guid skuId, decimal qty, string disposal)
    {
        if (woId == Guid.Empty)
        {
            return Result<ByProduct>.Failure(Errors.Validation("WoId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<ByProduct>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<ByProduct>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (disposal is not (Restock or Scrap or Return))
        {
            return Result<ByProduct>.Failure(Errors.Validation("Disposal must be RESTOCK, SCRAP or RETURN."));
        }

        return Result<ByProduct>.Success(new ByProduct(woId, skuId, qty, disposal));
    }
}
