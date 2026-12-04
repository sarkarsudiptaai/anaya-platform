using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// One line per product in a putaway, saying which storage location it goes
/// to. The same SKU may appear on several lines of one putaway at different
/// locations (a receipt split across locations) — there is no uniqueness rule
/// beyond the line itself. The handler checks that the location belongs to
/// the putaway's warehouse; the entity only guards its own quantities.
/// </summary>
public sealed class PutawayLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PutawayId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public Guid LocationId { get; private set; }
    public decimal Qty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PutawayLine()
    {
    }

    private PutawayLine(Guid putawayId, Guid skuId, Guid locationId, decimal qty)
    {
        Id = Guid.NewGuid();
        PutawayId = putawayId;
        SkuId = skuId;
        LocationId = locationId;
        Qty = qty;
    }

    public static Result<PutawayLine> Create(Guid putawayId, Guid skuId, Guid locationId, decimal qty)
    {
        if (putawayId == Guid.Empty)
        {
            return Result<PutawayLine>.Failure(Errors.Validation("PutawayId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<PutawayLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (locationId == Guid.Empty)
        {
            return Result<PutawayLine>.Failure(Errors.Validation("LocationId is required."));
        }

        if (qty <= 0)
        {
            return Result<PutawayLine>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        return Result<PutawayLine>.Success(new PutawayLine(putawayId, skuId, locationId, qty));
    }
}
