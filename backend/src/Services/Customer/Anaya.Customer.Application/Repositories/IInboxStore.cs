namespace Anaya.Customer.Application.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Inventory's
/// <c>IInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. The implementation lives in
/// Infrastructure and uses the same DbContext as the handlers, so the inbox
/// row and the caller's changes commit in one transaction — the caller saves,
/// not this.
///
/// Customer has no consumers (it publishes only: points are earned and
/// redeemed through this API by the till/POS, not by an inbound event — a
/// PosSaleCompleted consumer would change that design and would need the
/// earn rule, which the DDL does not specify), but this interface still
/// exists — Infrastructure's EfInboxStore implements it and the DI
/// registration references it, so the Infrastructure and Api builds fail
/// with CS0246 without this file (this bit Warehouse, whose
/// Domain+Application track omitted it). It stays in place for the first
/// consumer this service gets.
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
