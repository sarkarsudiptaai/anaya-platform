using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>One line on a goods receipt: what arrived, what QC accepted, what was rejected. QtyRejected is derived.</summary>
public sealed class GoodsReceiptLine : IAuditable
{
    public const string QcPending = "PENDING";
    public const string QcPass = "PASS";
    public const string QcFail = "FAIL";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid GrnId { get; private set; }
    public Guid PoLineId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal QtyReceived { get; private set; }
    public decimal QtyAccepted { get; private set; }
    public decimal QtyRejected { get; private set; }
    /// <summary>References inventory.batches; no FK across services.</summary>
    public Guid? BatchId { get; private set; }
    public string QcStatus { get; private set; } = QcPending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    public bool IsQcDecided => QcStatus is QcPass or QcFail;

    // EF Core.
    private GoodsReceiptLine()
    {
    }

    private GoodsReceiptLine(Guid grnId, Guid poLineId, Guid skuId,
        decimal qtyReceived, decimal qtyAccepted, Guid? batchId)
    {
        Id = Guid.NewGuid();
        GrnId = grnId;
        PoLineId = poLineId;
        SkuId = skuId;
        QtyReceived = qtyReceived;
        QtyAccepted = qtyAccepted;
        QtyRejected = qtyReceived - qtyAccepted;
        BatchId = batchId;
    }

    public static Result<GoodsReceiptLine> Create(Guid grnId, Guid poLineId, Guid skuId,
        decimal qtyReceived, decimal qtyAccepted, Guid? batchId)
    {
        if (grnId == Guid.Empty)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("GrnId is required."));
        }

        if (poLineId == Guid.Empty)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("PoLineId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qtyReceived <= 0)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("QtyReceived must be greater than zero."));
        }

        if (qtyAccepted < 0)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("QtyAccepted cannot be negative."));
        }

        if (qtyAccepted > qtyReceived)
        {
            return Result<GoodsReceiptLine>.Failure(Errors.Validation("QtyAccepted cannot exceed QtyReceived."));
        }

        return Result<GoodsReceiptLine>.Success(new GoodsReceiptLine(grnId, poLineId, skuId,
            qtyReceived, qtyAccepted, batchId));
    }

    /// <summary>
    /// Records the QC outcome. A failed line accepts nothing: its whole received
    /// quantity becomes rejected, so posting the GRN never moves failed stock
    /// into the purchase order or inventory.
    /// </summary>
    public Result ApplyQc(bool passed)
    {
        if (QcStatus != QcPending)
        {
            return Result.Failure(Errors.Validation($"QC has already been recorded for this line (current: {QcStatus})."));
        }

        if (passed)
        {
            QcStatus = QcPass;
        }
        else
        {
            QcStatus = QcFail;
            QtyAccepted = 0;
            QtyRejected = QtyReceived;
        }

        return Result.Success();
    }
}
