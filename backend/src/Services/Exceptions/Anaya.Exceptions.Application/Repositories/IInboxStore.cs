namespace Anaya.Exceptions.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Planning's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Exceptions has no consumers (it publishes only: anomalies arrive through
/// this API from whatever detector raises them, not by inbound events — a
/// consumer on Inventory's InventoryStockAdjusted or Planning's
/// ForecastEvaluated would need the detection rule itself, i.e. which rule
/// fires on which event payload and with what severity, and the DDL carries
/// no rule definitions — rule_code is a string the detector supplies — so
/// no consumer is invented here), but this interface still exists —
/// Infrastructure's EfInboxStore implements it and the DI registration
/// references it, so the Infrastructure and Api builds fail with CS0246
/// without this file (this bit Warehouse, whose Domain+Application track
/// omitted it). It stays in place for the first consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
