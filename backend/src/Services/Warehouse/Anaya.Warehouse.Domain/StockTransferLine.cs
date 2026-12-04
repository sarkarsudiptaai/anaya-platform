using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// One line per product in a stock transfer, with sent and received
/// quantities. QtyReceived starts at 0 and is set at receipt; it may end up
/// below Qty (short receipt) but never above it — the handler enforces that.
/// </summary>
public sealed class StockTransferLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid TransferId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal QtyReceived { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockTransferLine()
    {
    }

    private StockTransferLine(Guid transferId, Guid skuId, decimal qty)
    {
        Id = Guid.NewGuid();
        TransferId = transferId;
        SkuId = skuId;
        Qty = qty;
        QtyReceived = 0;
    }

    public static Result<StockTransferLine> Create(Guid transferId, Guid skuId, decimal qty)
    {
        if (transferId == Guid.Empty)
        {
            return Result<StockTransferLine>.Failure(Errors.Validation("TransferId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<StockTransferLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<StockTransferLine>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        return Result<StockTransferLine>.Success(new StockTransferLine(transferId, skuId, qty));
    }

    /// <summary>
    /// Records what arrived for this line. Only callable while the transfer is
    /// in transit (the handler enforces the parent status); a short receipt is
    /// allowed, an over-receipt is not.
    /// </summary>
    public Result RecordReceived(decimal qtyReceived)
    {
        if (qtyReceived < 0)
        {
            return Result.Failure(Errors.Validation("QtyReceived must not be negative."));
        }

        if (qtyReceived > Qty)
        {
            return Result.Failure(Errors.Validation(
                $"QtyReceived ({qtyReceived}) cannot exceed the sent quantity ({Qty})."));
        }

        QtyReceived = qtyReceived;
        return Result.Success();
    }
}
