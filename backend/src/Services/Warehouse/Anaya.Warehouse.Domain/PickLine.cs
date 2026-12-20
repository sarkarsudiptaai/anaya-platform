using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// One line per product in a pick, saying which storage location it was
/// picked from and how much was picked. QtyPicked is what was actually
/// collected — a short pick (less than ordered) is recorded as-is; the
/// shortfall is the Orders service's concern, not a failure here. The
/// handler checks that the location belongs to the pick's warehouse.
/// </summary>
public sealed class PickLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PickId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public Guid LocationId { get; private set; }
    public decimal QtyPicked { get; private set; }
    /// <summary>Ordered quantity when the pick was generated from a
    /// fulfilment (Slice 7 scan verification); null for ad-hoc picks.
    /// Short pick = QtyPicked &lt; QtyOrdered, recorded, never hidden.</summary>
    public decimal? QtyOrdered { get; private set; }
    /// <summary>Tote/carton identity the picked goods went into (S-E6.5).</summary>
    public string? CartonCode { get; private set; }
    public bool IsShortPick =>
        QtyOrdered is { } ordered && QtyPicked < ordered;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PickLine()
    {
    }

    private PickLine(Guid pickId, Guid skuId, Guid locationId, decimal qtyPicked)
    {
        Id = Guid.NewGuid();
        PickId = pickId;
        SkuId = skuId;
        LocationId = locationId;
        QtyPicked = qtyPicked;
    }

    public static Result<PickLine> Create(Guid pickId, Guid skuId, Guid locationId,
        decimal qtyPicked, decimal? qtyOrdered = null, string? cartonCode = null)
    {
        if (pickId == Guid.Empty)
        {
            return Result<PickLine>.Failure(Errors.Validation("PickId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<PickLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (locationId == Guid.Empty)
        {
            return Result<PickLine>.Failure(Errors.Validation("LocationId is required."));
        }

        if (qtyPicked <= 0)
        {
            return Result<PickLine>.Failure(Errors.Validation("QtyPicked must be greater than zero."));
        }

        if (qtyOrdered is <= 0)
        {
            return Result<PickLine>.Failure(Errors.Validation(
                "QtyOrdered must be greater than zero when given."));
        }

        var line = new PickLine(pickId, skuId, locationId, qtyPicked)
        {
            QtyOrdered = qtyOrdered,
            CartonCode = string.IsNullOrWhiteSpace(cartonCode)
                ? null : cartonCode.Trim(),
        };
        return Result<PickLine>.Success(line);
    }

    /// <summary>Continuous scanning accumulates onto the same line
    /// (S-E6.5): each scan of the same SKU at the same location adds.</summary>
    public Result AddPicked(decimal qty, string? cartonCode = null)
    {
        if (qty <= 0)
            return Result.Failure(Errors.Validation(
                "Scanned quantity must be greater than zero."));
        QtyPicked += qty;
        if (!string.IsNullOrWhiteSpace(cartonCode))
            CartonCode = cartonCode.Trim();
        return Result.Success();
    }
}
