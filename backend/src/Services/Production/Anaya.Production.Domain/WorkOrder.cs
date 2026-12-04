using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// A work order to make a finished product from a bill of materials. Lifecycle:
/// DRAFT → RELEASED → IN_PROGRESS → QC_PENDING → COMPLETED → CLOSED, or
/// CANCELLED from DRAFT/RELEASED/IN_PROGRESS. Finished goods are received only
/// after quality check: a production receipt requires the order in QC_PENDING
/// with a PASS inspection (enforced in the receipt handler). Quantities move
/// only through receipts — QtyProduced is never edited directly — and a receipt
/// can never push QtyProduced past QtyPlanned.
/// </summary>
public sealed class WorkOrder : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Released = "RELEASED";
    public const string InProgress = "IN_PROGRESS";
    public const string QcPending = "QC_PENDING";
    public const string Completed = "COMPLETED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string WoNumber { get; private set; } = string.Empty;
    public Guid BomId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid FgSkuId { get; private set; }
    /// <summary>
    /// The store (or plant) that runs this work order. References
    /// identity.stores; no FK across services. Added 2026-12-04: the
    /// receipt/issue events carry this store, so Inventory knows which
    /// store's stock moves — without it the consumers could not be wired.
    /// </summary>
    public Guid StoreId { get; private set; }
    public decimal QtyPlanned { get; private set; }
    public decimal QtyProduced { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateTimeOffset PlannedStart { get; private set; }
    public DateTimeOffset? PlannedEnd { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private WorkOrder()
    {
    }

    private WorkOrder(string woNumber, Guid bomId, Guid fgSkuId, Guid storeId,
        decimal qtyPlanned, DateTimeOffset plannedStart, DateTimeOffset? plannedEnd,
        string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        WoNumber = woNumber;
        BomId = bomId;
        FgSkuId = fgSkuId;
        StoreId = storeId;
        QtyPlanned = qtyPlanned;
        PlannedStart = plannedStart;
        PlannedEnd = plannedEnd;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<WorkOrder> Create(string woNumber, Guid bomId, Guid fgSkuId,
        Guid storeId, decimal qtyPlanned, DateTimeOffset plannedStart,
        DateTimeOffset? plannedEnd, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(woNumber))
        {
            return Result<WorkOrder>.Failure(Errors.Validation("WoNumber is required."));
        }

        if (bomId == Guid.Empty)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("BomId is required."));
        }

        if (fgSkuId == Guid.Empty)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("FgSkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("StoreId is required."));
        }

        if (qtyPlanned <= 0)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("QtyPlanned must be greater than zero."));
        }

        if (plannedStart == default)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("PlannedStart is required."));
        }

        if (plannedEnd.HasValue && plannedEnd.Value < plannedStart)
        {
            return Result<WorkOrder>.Failure(Errors.Validation("PlannedEnd cannot be before PlannedStart."));
        }

        return Result<WorkOrder>.Success(new WorkOrder(woNumber.Trim(), bomId, fgSkuId,
            storeId, qtyPlanned, plannedStart, plannedEnd,
            string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()));
    }

    /// <summary>True once receipts have covered the planned quantity.</summary>
    public bool IsFullyProduced => QtyProduced >= QtyPlanned;

    public Result Release()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT work order can be released (current status: {Status})."));
        }

        Status = Released;
        return Result.Success();
    }

    public Result Start()
    {
        if (Status != Released)
        {
            return Result.Failure(Errors.Validation($"Only a RELEASED work order can be started (current status: {Status})."));
        }

        Status = InProgress;
        return Result.Success();
    }

    public Result SubmitForQc()
    {
        if (Status != InProgress)
        {
            return Result.Failure(Errors.Validation($"Only an IN_PROGRESS work order can be submitted for QC (current status: {Status})."));
        }

        Status = QcPending;
        return Result.Success();
    }

    /// <summary>
    /// Applies one QC-passed receipt. Called by the receipt handler only — never
    /// by a controller directly. Caps at the planned quantity: over-receipt fails
    /// the whole posting, nothing is saved.
    /// </summary>
    public Result RecordReceipt(decimal qtyReceived)
    {
        if (Status != QcPending)
        {
            return Result.Failure(Errors.Validation($"Production can only be received against a QC_PENDING work order (current status: {Status})."));
        }

        if (qtyReceived <= 0)
        {
            return Result.Failure(Errors.Validation("QtyReceived must be greater than zero."));
        }

        if (QtyProduced + qtyReceived > QtyPlanned)
        {
            return Result.Failure(Errors.Validation(
                $"Receipt of {qtyReceived} would exceed the planned quantity {QtyPlanned} ({QtyProduced} already produced)."));
        }

        QtyProduced += qtyReceived;
        return Result.Success();
    }

    /// <summary>
    /// Supervisor's explicit completion — used for accepted short production as
    /// well as full production. Full production does not auto-complete: the
    /// supervisor confirms the order is done.
    /// </summary>
    public Result Complete()
    {
        if (Status != QcPending)
        {
            return Result.Failure(Errors.Validation($"Only a QC_PENDING work order can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status != Completed)
        {
            return Result.Failure(Errors.Validation($"Only a COMPLETED work order can be closed (current status: {Status})."));
        }

        Status = Closed;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or Released or InProgress))
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT, RELEASED or IN_PROGRESS work order can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
