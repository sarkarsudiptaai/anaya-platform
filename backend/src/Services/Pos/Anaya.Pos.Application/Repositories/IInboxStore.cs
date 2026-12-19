namespace Anaya.Pos.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Inventory's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// POS's first consumer (ReturnReceived, built 2026-12-19) uses this to
/// make redelivery a no-op; before that the interface existed only because
/// Infrastructure's EfInboxStore implements it and the DI registration
/// references it.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
