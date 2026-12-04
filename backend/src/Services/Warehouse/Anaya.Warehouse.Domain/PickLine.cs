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

    public static Result<PickLine> Create(Guid pickId, Guid skuId, Guid locationId, decimal qtyPicked)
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

        return Result<PickLine>.Success(new PickLine(pickId, skuId, locationId, qtyPicked));
    }
}
