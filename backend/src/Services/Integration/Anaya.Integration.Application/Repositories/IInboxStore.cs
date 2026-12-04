namespace Anaya.Integration.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Exceptions'
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Integration has no consumers (it publishes only: external systems,
/// configs, webhooks and jobs are created through this API by an operator,
/// and the vendor adapters that will use them do not exist yet — no live
/// vendor call is built here, interfaces + config only, per Babi's
/// decision 2026-12-04), but this interface still exists —
/// Infrastructure's EfInboxStore implements it and the DI registration
/// references it, so the Infrastructure and Api builds fail with CS0246
/// without this file (this bit Warehouse, whose Domain+Application track
/// omitted it). It stays in place for the first consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
