using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// Raw materials issued from stock to a work order for manufacturing. One row
/// per issue (append-style: issues are never edited, a wrong issue is corrected
/// by a new record). The handler caps the cumulative issued quantity at the BOM
/// requirement — qty_per_unit × qty_planned × (1 + scrap%) — so a work order
/// can never draw more raw material than its bill allows.
/// </summary>
public sealed class RawMaterialIssue : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WoId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid RawSkuId { get; private set; }
    public decimal QtyIssued { get; private set; }
    public Guid? IssuedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private RawMaterialIssue()
    {
    }

    private RawMaterialIssue(Guid woId, Guid rawSkuId, decimal qtyIssued, Guid? issuedBy)
    {
        Id = Guid.NewGuid();
        WoId = woId;
        RawSkuId = rawSkuId;
        QtyIssued = qtyIssued;
        IssuedBy = issuedBy;
    }

    public static Result<RawMaterialIssue> Create(Guid woId, Guid rawSkuId,
        decimal qtyIssued, Guid? issuedBy)
    {
        if (woId == Guid.Empty)
        {
            return Result<RawMaterialIssue>.Failure(Errors.Validation("WoId is required."));
        }

        if (rawSkuId == Guid.Empty)
        {
            return Result<RawMaterialIssue>.Failure(Errors.Validation("RawSkuId is required."));
        }

        if (qtyIssued <= 0)
        {
            return Result<RawMaterialIssue>.Failure(Errors.Validation("QtyIssued must be greater than zero."));
        }

        return Result<RawMaterialIssue>.Success(new RawMaterialIssue(woId, rawSkuId, qtyIssued, issuedBy));
    }
}
