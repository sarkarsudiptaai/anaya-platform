using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// One raw material in a bill of materials, with the quantity needed for one
/// finished unit. Lines only change while the BOM is DRAFT — an ACTIVE BOM is
/// frozen; a change means a new BOM version.
/// </summary>
public sealed class BomLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid BomId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid RawSkuId { get; private set; }
    /// <summary>References catalog.uoms; no FK across services.</summary>
    public Guid? UomId { get; private set; }
    public decimal QtyPerUnit { get; private set; }
    public decimal? ScrapPct { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private BomLine()
    {
    }

    private BomLine(Guid bomId, Guid rawSkuId, Guid? uomId, decimal qtyPerUnit, decimal? scrapPct)
    {
        Id = Guid.NewGuid();
        BomId = bomId;
        RawSkuId = rawSkuId;
        UomId = uomId;
        QtyPerUnit = qtyPerUnit;
        ScrapPct = scrapPct;
    }

    public static Result<BomLine> Create(Guid bomId, Guid rawSkuId, Guid? uomId,
        decimal qtyPerUnit, decimal? scrapPct)
    {
        if (bomId == Guid.Empty)
        {
            return Result<BomLine>.Failure(Errors.Validation("BomId is required."));
        }

        if (rawSkuId == Guid.Empty)
        {
            return Result<BomLine>.Failure(Errors.Validation("RawSkuId is required."));
        }

        if (qtyPerUnit <= 0)
        {
            return Result<BomLine>.Failure(Errors.Validation("QtyPerUnit must be greater than zero."));
        }

        if (scrapPct.HasValue && (scrapPct.Value < 0 || scrapPct.Value > 100))
        {
            return Result<BomLine>.Failure(Errors.Validation("ScrapPct must be between 0 and 100."));
        }

        return Result<BomLine>.Success(new BomLine(bomId, rawSkuId, uomId, qtyPerUnit, scrapPct));
    }
}
