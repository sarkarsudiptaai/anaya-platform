using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// Picking work to collect ordered goods from storage locations for dispatch.
/// Created by warehouse staff for a sales order (the OrderId is supplied by
/// the caller — the order itself is the Orders service's document; this is
/// the physical pick work). Lifecycle: DRAFT → IN_PROGRESS → COMPLETED,
/// CANCELLED from DRAFT or IN_PROGRESS. Completing requires at least one
/// line. Picking moves no stock by itself — Inventory owns quantities; the
/// pick record is what was collected, where from, and by whom.
/// </summary>
public sealed class Pick : IAuditable
{
    public const string Draft = "DRAFT";
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References sales.orders (Orders service, 5009); no FK across services.</summary>
    public Guid OrderId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public string Status { get; private set; } = Draft;
    public Guid? Picker { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Pick()
    {
    }

    private Pick(Guid orderId, Guid warehouseId, Guid? picker)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        WarehouseId = warehouseId;
        Picker = picker;
    }

    public static Result<Pick> Create(Guid orderId, Guid warehouseId, Guid? picker)
    {
        if (orderId == Guid.Empty)
        {
            return Result<Pick>.Failure(Errors.Validation("OrderId is required."));
        }

        if (warehouseId == Guid.Empty)
        {
            return Result<Pick>.Failure(Errors.Validation("WarehouseId is required."));
        }

        if (picker.HasValue && picker.Value == Guid.Empty)
        {
            return Result<Pick>.Failure(Errors.Validation("Picker must not be empty when given."));
        }

        return Result<Pick>.Success(new Pick(orderId, warehouseId, picker));
    }

    public Result Start()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT pick can be started (current status: {Status})."));
        }

        Status = InProgress;
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != InProgress)
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_PROGRESS pick can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or InProgress))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT or IN_PROGRESS pick can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
