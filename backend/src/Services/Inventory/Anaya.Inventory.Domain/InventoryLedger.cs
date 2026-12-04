using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// One row of the append-only inventory ledger: every physical stock movement
/// in the platform lands here. Quantities ONLY, never money (Gate G1 —
/// valuation is Finance's job, not Inventory's). Rows are never updated or
/// deleted; a correction is a new reversing movement. <c>Qty</c> is always
/// positive — the direction comes from <c>MovementType</c>, never from the
/// sign. This entity deliberately does NOT implement <c>IAuditable</c>: the
/// table has no updated_at / version columns.
/// </summary>
public sealed class InventoryLedger : IHasTenant, IHasCreatedAt
{
    public const string In = "IN";
    public const string Out = "OUT";
    public const string TransferIn = "TRANSFER_IN";
    public const string TransferOut = "TRANSFER_OUT";
    public const string Adjustment = "ADJUSTMENT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    /// <summary>Free text naming the source document kind (GRN, WORK_ORDER, TRANSFER, ADJUSTMENT, CYCLE_COUNT, POS_SALE …).</summary>
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string? DocumentNumber { get; private set; }
    public string MovementType { get; private set; } = string.Empty;
    public decimal Qty { get; private set; }
    /// <summary>References catalog.uoms; no FK across services.</summary>
    public Guid? UomId { get; private set; }
    /// <summary>References inventory.batches; no FK across services.</summary>
    public Guid? BatchId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private InventoryLedger()
    {
    }

    private InventoryLedger(Guid skuId, Guid storeId, string documentType, Guid documentId,
        string? documentNumber, string movementType, decimal qty, Guid? uomId,
        Guid? batchId, string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
        DocumentType = documentType;
        DocumentId = documentId;
        DocumentNumber = documentNumber;
        MovementType = movementType;
        Qty = qty;
        UomId = uomId;
        BatchId = batchId;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<InventoryLedger> Create(Guid skuId, Guid storeId, string documentType,
        Guid documentId, string? documentNumber, string movementType, decimal qty,
        Guid? uomId, Guid? batchId, string? idempotencyKey)
    {
        if (skuId == Guid.Empty)
        {
            return Result<InventoryLedger>.Failure(Errors.Validation("SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<InventoryLedger>.Failure(Errors.Validation("StoreId is required."));
        }

        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<InventoryLedger>.Failure(Errors.Validation("DocumentType is required."));
        }

        if (documentId == Guid.Empty)
        {
            return Result<InventoryLedger>.Failure(Errors.Validation("DocumentId is required."));
        }

        if (movementType is not (In or Out or TransferIn or TransferOut or Adjustment))
        {
            return Result<InventoryLedger>.Failure(Errors.Validation(
                "MovementType must be IN, OUT, TRANSFER_IN, TRANSFER_OUT or ADJUSTMENT."));
        }

        if (qty <= 0)
        {
            return Result<InventoryLedger>.Failure(Errors.Validation(
                "Qty must be greater than zero — direction comes from MovementType, never from the sign."));
        }

        return Result<InventoryLedger>.Success(new InventoryLedger(skuId, storeId,
            documentType.Trim(), documentId, documentNumber, movementType, qty,
            uomId, batchId, idempotencyKey));
    }
}
