namespace Anaya.GST.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Finance's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// GST has no consumers (it publishes only: the tax legs arrive through
/// this API by operator/system calls, not by inbound events — a consumer on
/// Finance's JournalEntryPosted or POS's PosSaleCompleted would need the
/// tax-computation rules, i.e. which rate applies to which document and
/// how the CGST/SGST/IGST split is decided, and the DDL carries no rate
/// table, no HSN-rate mapping and no place-of-supply rule — the sql/13
/// header says the slab rates and HSN codes come from the master-data
/// freeze and nothing is seeded — so no consumer is invented here), but
/// this interface still exists — Infrastructure's EfInboxStore implements
/// it and the DI registration references it, so the Infrastructure and Api
/// builds fail with CS0246 without this file (this bit Warehouse, whose
/// Domain+Application track omitted it). It stays in place for the first
/// consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
