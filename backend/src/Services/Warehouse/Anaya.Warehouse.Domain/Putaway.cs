using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// Putaway work to move received goods from the dock into storage locations.
/// Created by warehouse staff for a posted GRN (the GrnId is supplied by the
/// caller — the GRN itself is Procurement's document, already received into
/// stock by Inventory; this is the physical dock-to-location work, not the
/// stock posting). Lifecycle: DRAFT → IN_PROGRESS → COMPLETED. There is no
/// CANCELLED state in the DDL: a putaway that will not happen is left DRAFT,
/// not deleted — the record is the audit trail of what was planned. Lines are
/// added while DRAFT or IN_PROGRESS; completing requires at least one line.
/// </summary>
public sealed class Putaway : IAuditable
{
    public const string Draft = "DRAFT";
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References procurement.goods_receipts; no FK across services.</summary>
    public Guid GrnId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateOnly? PutawayDate { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Putaway()
    {
    }

    private Putaway(Guid grnId, Guid warehouseId, DateOnly? putawayDate)
    {
        Id = Guid.NewGuid();
        GrnId = grnId;
        WarehouseId = warehouseId;
        PutawayDate = putawayDate;
    }

    public static Result<Putaway> Create(Guid grnId, Guid warehouseId, DateOnly? putawayDate)
    {
        if (grnId == Guid.Empty)
        {
            return Result<Putaway>.Failure(Errors.Validation("GrnId is required."));
        }

        if (warehouseId == Guid.Empty)
        {
            return Result<Putaway>.Failure(Errors.Validation("WarehouseId is required."));
        }

        return Result<Putaway>.Success(new Putaway(grnId, warehouseId, putawayDate));
    }

    public Result Start()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT putaway can be started (current status: {Status})."));
        }

        Status = InProgress;
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != InProgress)
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_PROGRESS putaway can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }
}
