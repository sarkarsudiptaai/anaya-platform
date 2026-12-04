namespace Anaya.Planning.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from GST's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Planning has no consumers (it publishes only: actual quantities arrive
/// through this API via RecordActualQty, not by inbound events — a consumer
/// on POS's PosSaleCompleted or Inventory's InventoryStockAdjusted would
/// need the actuals-aggregation rule, i.e. how sales are bucketed into
/// per-SKU/store/period actuals and how returns are treated, and the DDL
/// carries no such rule — so no consumer is invented here), but this
/// interface still exists — Infrastructure's EfInboxStore implements it and
/// the DI registration references it, so the Infrastructure and Api builds
/// fail with CS0246 without this file (this bit Warehouse, whose
/// Domain+Application track omitted it). It stays in place for the first
/// consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
