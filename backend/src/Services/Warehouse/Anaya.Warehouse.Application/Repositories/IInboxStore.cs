namespace Anaya.Warehouse.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Inventory's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Added 2026-12-04 during verification: Warehouse has no consumers, so the
/// Domain+Application track did not create it — but Infrastructure's
/// EfInboxStore implements this interface and the DI registration references
/// it, so the Infrastructure and Api builds failed with CS0246 until this
/// file existed. It stays in place for the first consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
