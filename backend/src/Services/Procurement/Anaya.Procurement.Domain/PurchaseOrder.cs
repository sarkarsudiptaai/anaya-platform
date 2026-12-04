using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>
/// A purchase order raised against a supplier for a store. Lifecycle:
/// DRAFT → (approve records ApprovedBy, still DRAFT) → SENT → PARTIALLY_RECEIVED
/// → RECEIVED → CLOSED, or CANCELLED from DRAFT/SENT. Receipt progress is driven
/// by posting goods receipts, never by editing the order.
/// </summary>
public sealed class PurchaseOrder : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Sent = "SENT";
    public const string PartiallyReceived = "PARTIALLY_RECEIVED";
    public const string Received = "RECEIVED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string PoNumber { get; private set; } = string.Empty;
    public Guid SupplierId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateOnly OrderDate { get; private set; }
    public DateOnly? ExpectedDate { get; private set; }
    public decimal TotalAmount { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PurchaseOrder()
    {
    }

    private PurchaseOrder(string poNumber, Guid supplierId, Guid storeId,
        DateOnly orderDate, DateOnly? expectedDate, string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        PoNumber = poNumber;
        SupplierId = supplierId;
        StoreId = storeId;
        OrderDate = orderDate;
        ExpectedDate = expectedDate;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<PurchaseOrder> Create(string poNumber, Guid supplierId, Guid storeId,
        DateOnly orderDate, DateOnly? expectedDate, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(poNumber))
        {
            return Result<PurchaseOrder>.Failure(Errors.Validation("PO number is required."));
        }

        if (supplierId == Guid.Empty)
        {
            return Result<PurchaseOrder>.Failure(Errors.Validation("SupplierId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<PurchaseOrder>.Failure(Errors.Validation("StoreId is required."));
        }

        if (orderDate == default)
        {
            return Result<PurchaseOrder>.Failure(Errors.Validation("OrderDate is required."));
        }

        if (expectedDate.HasValue && expectedDate.Value < orderDate)
        {
            return Result<PurchaseOrder>.Failure(Errors.Validation("ExpectedDate cannot be before OrderDate."));
        }

        return Result<PurchaseOrder>.Success(new PurchaseOrder(poNumber.Trim(), supplierId,
            storeId, orderDate, expectedDate,
            string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()));
    }

    /// <summary>Recomputes the order total from its lines. Called by the handler after lines change.</summary>
    public void RecalculateTotal(IReadOnlyList<PurchaseOrderLine> lines)
    {
        TotalAmount = lines.Sum(l => l.LineTotal);
    }

    /// <summary>
    /// Maker-checker approval: records who approved. The order stays DRAFT until
    /// it is submitted; approval alone never sends it to the supplier.
    /// </summary>
    public Result Approve(Guid approvedBy)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT purchase order can be approved (current status: {Status})."));
        }

        if (approvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ApprovedBy is required."));
        }

        ApprovedBy = approvedBy;
        return Result.Success();
    }

    /// <summary>Sends an approved DRAFT order to the supplier.</summary>
    public Result Submit()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT purchase order can be submitted (current status: {Status})."));
        }

        if (ApprovedBy is null)
        {
            return Result.Failure(Errors.Validation("Purchase order must be approved before it is sent."));
        }

        Status = Sent;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or Sent))
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT or SENT purchase order can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }

    /// <summary>Called when a goods receipt posts and some (not all) lines are fully received.</summary>
    public Result MarkPartiallyReceived()
    {
        if (Status is not (Sent or PartiallyReceived))
        {
            return Result.Failure(Errors.Validation($"Purchase order cannot move to PARTIALLY_RECEIVED from {Status}."));
        }

        Status = PartiallyReceived;
        return Result.Success();
    }

    /// <summary>Called when a goods receipt posts and every line is fully received.</summary>
    public Result MarkReceived()
    {
        if (Status is not (Sent or PartiallyReceived))
        {
            return Result.Failure(Errors.Validation($"Purchase order cannot move to RECEIVED from {Status}."));
        }

        Status = Received;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status != Received)
        {
            return Result.Failure(Errors.Validation($"Only a RECEIVED purchase order can be closed (current status: {Status})."));
        }

        Status = Closed;
        return Result.Success();
    }
}
