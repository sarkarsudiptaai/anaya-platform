namespace Anaya.Inventory.Application;

/// <summary>Scan-to-register deduction (Slice 7, S-E6.9): one scanned
/// product registered on a handheld/till deducts from the store's stock
/// atomically against governed availability (ATP). Qty is base units
/// (pack multiplier applied by the caller from the barcode register).
/// IdempotencyKey makes a retried scan post exactly once.</summary>
public sealed record ScanDeductRequest(Guid SkuId, Guid StoreId, decimal Qty,
    string IdempotencyKey, Guid? BatchId = null, Guid? DeviceId = null,
    string? Reference = null);

public sealed record ScanDeductResponse(Guid SkuId, Guid StoreId, decimal Qty,
    decimal PhysicalQty, decimal AvailableQty, bool WasReplay,
    string DocumentType);

/// <summary>One recount-queue line (S-E6.4): variance beyond tolerance.</summary>
public sealed record RecountLineResponse(Guid CycleCountId, Guid LineId,
    Guid SkuId, decimal CountedQty, decimal VarianceQty, decimal ToleranceQty);
