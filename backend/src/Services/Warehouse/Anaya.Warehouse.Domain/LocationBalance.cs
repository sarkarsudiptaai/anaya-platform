using Anaya.Shared.Kernel;
namespace Anaya.Warehouse.Domain;
/// <summary>Slice 8 (S-E8.10): qty of one SKU in one storage location.
/// Putaway completion adds, pick completion deducts; never negative.
/// Sum over locations reconciles to Inventory store physical (query).</summary>
public sealed class LocationBalance : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WarehouseId { get; private set; }
    public Guid LocationId { get; private set; }
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private LocationBalance() { }
    public static Result<LocationBalance> Create(Guid warehouseId, Guid locationId, Guid skuId)
    {
        if (warehouseId == Guid.Empty || locationId == Guid.Empty || skuId == Guid.Empty)
            return Result<LocationBalance>.Failure(Errors.Validation("WarehouseId, LocationId and SkuId are required."));
        return Result<LocationBalance>.Success(new LocationBalance
        { Id = Guid.NewGuid(), WarehouseId = warehouseId, LocationId = locationId, SkuId = skuId });
    }
    public Result Add(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        Qty += qty; return Result.Success();
    }
    public Result Deduct(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        if (qty > Qty) return Result.Failure(Errors.Validation(
            $"Cannot pick {qty}: only {Qty} in this location. Short-pick exception required."));
        Qty -= qty; return Result.Success();
    }
}
/// <summary>S-E8.10 short-pick exception workflow record (OPEN → RESOLVED).</summary>
public sealed class ShortPickException : IAuditable
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PickId { get; private set; }
    public Guid SkuId { get; private set; }
    public Guid LocationId { get; private set; }
    public decimal QtyOrdered { get; private set; }
    public decimal QtyPicked { get; private set; }
    public decimal ShortQty => QtyOrdered - QtyPicked;
    public string Status { get; private set; } = Open;
    public string? Resolution { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private ShortPickException() { }
    public static ShortPickException Create(Guid pickId, Guid skuId, Guid locationId,
        decimal qtyOrdered, decimal qtyPicked) => new()
    {
        Id = Guid.NewGuid(), PickId = pickId, SkuId = skuId, LocationId = locationId,
        QtyOrdered = qtyOrdered, QtyPicked = qtyPicked,
    };
    public Result Resolve(string resolution)
    {
        if (Status != Open) return Result.Failure(Errors.Validation("Only an OPEN short-pick exception can be resolved."));
        if (string.IsNullOrWhiteSpace(resolution)) return Result.Failure(Errors.Validation("Resolution is required (recount/reallocate/accept-short)."));
        Status = Resolved; Resolution = resolution.Trim(); return Result.Success();
    }
}
