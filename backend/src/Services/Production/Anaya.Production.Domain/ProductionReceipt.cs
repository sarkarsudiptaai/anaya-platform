using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// Finished goods received into stock from a work order. A receipt row IS the
/// posting — there is no draft state. The receipt handler creates it only for a
/// QC_PENDING work order with a PASS inspection, and the same transaction
/// advances the work order's produced quantity and publishes
/// <c>ProductionReceiptPosted</c> so Inventory can post stock without a
/// follow-up read.
/// </summary>
public sealed class ProductionReceipt : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WoId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid FgSkuId { get; private set; }
    public decimal QtyReceived { get; private set; }
    /// <summary>References inventory.batches; no FK across services.</summary>
    public Guid? BatchId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ProductionReceipt()
    {
    }

    private ProductionReceipt(Guid woId, Guid fgSkuId, decimal qtyReceived, Guid? batchId)
    {
        Id = Guid.NewGuid();
        WoId = woId;
        FgSkuId = fgSkuId;
        QtyReceived = qtyReceived;
        BatchId = batchId;
    }

    public static Result<ProductionReceipt> Create(Guid woId, Guid fgSkuId,
        decimal qtyReceived, Guid? batchId)
    {
        if (woId == Guid.Empty)
        {
            return Result<ProductionReceipt>.Failure(Errors.Validation("WoId is required."));
        }

        if (fgSkuId == Guid.Empty)
        {
            return Result<ProductionReceipt>.Failure(Errors.Validation("FgSkuId is required."));
        }

        if (qtyReceived <= 0)
        {
            return Result<ProductionReceipt>.Failure(Errors.Validation("QtyReceived must be greater than zero."));
        }

        return Result<ProductionReceipt>.Success(new ProductionReceipt(woId, fgSkuId, qtyReceived, batchId));
    }
}
