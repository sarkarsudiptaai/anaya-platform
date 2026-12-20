using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Stock allocated from one store or warehouse to another store or sales
/// channel, checked against available stock at creation. Lifecycle:
/// DRAFT → APPROVED → COMPLETED, CANCELLED from DRAFT or APPROVED. Approval is
/// what commits the hold (the balance's allocated bucket); completion is what
/// moves the stock physically (transfer out of the source store, transfer in
/// at the destination). An allocation with no destination store is a channel
/// earmark: it can be approved and cancelled, but it cannot complete — there
/// is nowhere to move the stock to.
/// </summary>
public sealed class StockAllocation : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";
    public const string Completed = "COMPLETED"; // legacy terminal, pre-Slice-8 rows
    public const string Dispatched = "DISPATCHED";
    public const string PartiallyReceived = "PARTIALLY_RECEIVED";
    public const string Received = "RECEIVED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid FromStoreId { get; private set; }
    /// <summary>References identity.stores; no FK across services. Null = channel earmark, no destination store.</summary>
    public Guid? ToStoreId { get; private set; }
    public string? Channel { get; private set; }
    public decimal Qty { get; private set; }
    public string Status { get; private set; } = Draft;
    public string? AtpRuleRef { get; private set; }
    public decimal QtyDispatched { get; private set; }
    public decimal QtyReceived { get; private set; }
    public decimal VarianceQty { get; private set; }
    public DateTimeOffset? DispatchedAt { get; private set; }
    public DateTimeOffset? ReceivedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockAllocation()
    {
    }

    private StockAllocation(Guid skuId, Guid fromStoreId, Guid? toStoreId, string? channel,
        decimal qty, string? atpRuleRef)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        FromStoreId = fromStoreId;
        ToStoreId = toStoreId;
        Channel = channel;
        Qty = qty;
        AtpRuleRef = atpRuleRef;
    }

    public static Result<StockAllocation> Create(Guid skuId, Guid fromStoreId, Guid? toStoreId,
        string? channel, decimal qty, string? atpRuleRef)
    {
        if (skuId == Guid.Empty)
        {
            return Result<StockAllocation>.Failure(Errors.Validation("SkuId is required."));
        }

        if (fromStoreId == Guid.Empty)
        {
            return Result<StockAllocation>.Failure(Errors.Validation("FromStoreId is required."));
        }

        if (toStoreId.HasValue && toStoreId.Value == fromStoreId)
        {
            return Result<StockAllocation>.Failure(Errors.Validation(
                "ToStoreId must differ from FromStoreId."));
        }

        if (qty <= 0)
        {
            return Result<StockAllocation>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        return Result<StockAllocation>.Success(new StockAllocation(skuId, fromStoreId,
            toStoreId, channel, qty, atpRuleRef));
    }

    public Result Approve()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT allocation can be approved (current status: {Status})."));
        }

        Status = Approved;
        return Result.Success();
    }

    /// <summary>Slice 8 (S-E8.1): dispatch ships into in-transit; destination
    /// cannot sell it until receipt is confirmed. Replaces teleport-complete.</summary>
    public Result Dispatch(DateTimeOffset now)
    {
        if (Status != Approved)
            return Result.Failure(Errors.Validation(
                $"Only an APPROVED allocation can be dispatched (current status: {Status})."));
        if (!ToStoreId.HasValue)
            return Result.Failure(Errors.Validation(
                "An allocation with no destination store cannot dispatch — it is a channel earmark."));
        QtyDispatched = Qty; DispatchedAt = now; Status = Dispatched;
        return Result.Success();
    }
    /// <summary>Legacy name kept for callers/tests: now means dispatch.</summary>
    public Result Complete() => Dispatch(DateTimeOffset.UtcNow);

    /// <summary>Store confirms receipt of qty (cumulative). Short receipt stays
    /// PARTIALLY_RECEIVED with the remainder in transit; over-receipt rejected.</summary>
    public Result ConfirmReceipt(decimal qty, DateTimeOffset now)
    {
        if (Status is not (Dispatched or PartiallyReceived))
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED allocation can confirm receipt (current status: {Status})."));
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        if (QtyReceived + qty > QtyDispatched)
            return Result.Failure(Errors.Validation(
                $"Over-receipt: dispatched {QtyDispatched}, already received {QtyReceived}, cannot receive {qty} more."));
        QtyReceived += qty; ReceivedAt = now;
        VarianceQty = QtyDispatched - QtyReceived;
        Status = QtyReceived == QtyDispatched ? Received : PartiallyReceived;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or Approved))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT or APPROVED allocation can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
