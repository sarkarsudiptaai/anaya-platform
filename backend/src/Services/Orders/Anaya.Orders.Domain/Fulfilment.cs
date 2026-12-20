using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// Picking, packing and dispatch of one order (Process T). Lifecycle:
/// DRAFT → PICKED → PACKED → DISPATCHED → DELIVERED, CANCELLED from
/// DRAFT/PICKED/PACKED. Dispatch is the point the stock actually leaves:
/// the handler moves the covered order lines' quantities from allocated to
/// fulfilled there, and only there — a fulfilment that never dispatches
/// fulfils nothing.
/// </summary>
public sealed class Fulfilment : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Picked = "PICKED";
    public const string Packed = "PACKED";
    public const string Dispatched = "DISPATCHED";
    public const string Delivered = "DELIVERED";
    public const string Cancelled = "CANCELLED";
    public const string PartiallyDelivered = "PARTIALLY_DELIVERED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References orders; in-service FK.</summary>
    public Guid OrderId { get; private set; }
    /// <summary>References warehouse.warehouses; no FK across services.</summary>
    public Guid? WarehouseId { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateTimeOffset? ShippedAt { get; private set; }
    // Slice 9 (S-E7.6): pack record feeding label + delivery charge.
    public int? CartonCount { get; private set; }
    public decimal? WeightKg { get; private set; }
    public string? Dimensions { get; private set; }
    public string? PackNote { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Fulfilment()
    {
    }

    private Fulfilment(Guid orderId, Guid? warehouseId)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        WarehouseId = warehouseId;
    }

    public static Result<Fulfilment> Create(Guid orderId, Guid? warehouseId)
    {
        if (orderId == Guid.Empty)
        {
            return Result<Fulfilment>.Failure(Errors.Validation("OrderId is required."));
        }

        if (warehouseId.HasValue && warehouseId.Value == Guid.Empty)
        {
            return Result<Fulfilment>.Failure(Errors.Validation(
                "WarehouseId must not be empty when given."));
        }

        return Result<Fulfilment>.Success(new Fulfilment(orderId, warehouseId));
    }

    /// <summary>Marks a DRAFT fulfilment picked. The handler requires at least one line first.</summary>
    public Result MarkPicked()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT fulfilment can be marked picked (current status: {Status})."));
        }

        Status = Picked;
        return Result.Success();
    }

    public Result RecordPack(int cartonCount, decimal? weightKg, string? dimensions, string? note)
    {
        if (Status is not (Picked or Packed))
        {
            return Result.Failure(Errors.Validation(
                $"Pack can only be recorded on a PICKED or PACKED fulfilment (current status: {Status})."));
        }

        if (cartonCount <= 0)
        {
            return Result.Failure(Errors.Validation("Carton count must be greater than zero."));
        }

        if (weightKg is < 0)
        {
            return Result.Failure(Errors.Validation("Weight cannot be negative."));
        }

        CartonCount = cartonCount;
        WeightKg = weightKg;
        Dimensions = string.IsNullOrWhiteSpace(dimensions) ? null : dimensions.Trim();
        PackNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return Result.Success();
    }

    public Result MarkPacked()
    {
        if (Status != Picked)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PICKED fulfilment can be marked packed (current status: {Status})."));
        }

        Status = Packed;
        return Result.Success();
    }

    /// <summary>
    /// Dispatches a PACKED fulfilment. The handler checks the over-fulfilment
    /// guard and moves the order lines' quantities first; this method only
    /// moves the state and stamps the ship time.
    /// </summary>
    public Result Dispatch()
    {
        if (Status != Packed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PACKED fulfilment can be dispatched (current status: {Status})."));
        }

        Status = Dispatched;
        ShippedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    /// <summary>Marks a DISPATCHED fulfilment delivered (driven by the delivery completing).</summary>
    public Result MarkPartiallyDelivered()
    {
        if (Status != Dispatched)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED fulfilment can become PARTIALLY_DELIVERED (current status: {Status})."));
        }

        Status = PartiallyDelivered;
        return Result.Success();
    }

    public Result MarkDelivered()
    {
        if (Status is not (Dispatched or PartiallyDelivered))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED or PARTIALLY_DELIVERED fulfilment can be marked delivered (current status: {Status})."));
        }

        Status = Delivered;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or Picked or Packed))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT, PICKED or PACKED fulfilment can be cancelled " +
                $"(current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
