namespace Anaya.Finance.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Inventory's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Finance has no consumers (it publishes only: the money legs arrive
/// through this API by operator/system calls, not by inbound events — a
/// consumer on Procurement's InvoiceMatched, Orders' OrderConfirmed or
/// POS's PosSaleCompleted would need the posting rules, i.e. which GL
/// accounts each event hits, and the chart of accounts is structure only
/// until the Phase 6 freeze, so no consumer is invented here), but this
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
