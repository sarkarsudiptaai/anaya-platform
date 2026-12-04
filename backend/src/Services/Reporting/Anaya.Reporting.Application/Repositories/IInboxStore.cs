namespace Anaya.Reporting.Application.Repositories;

/// <summary>
/// Idempotent inbox store over the <c>inbox_events</c> Mongo collection
/// (copied from Planning's <c>IInboxStore</c>, namespace-swapped).
/// Returns false when the event id was already recorded, so a redelivered
/// event is a no-op. The implementation lives in Infrastructure and uses
/// the same data store as the handlers, so the inbox row is written first
/// and the caller's changes follow — a failed value write is retried
/// cleanly by redelivery (see REPORTING_DESIGN_SPEC.md §5).
/// </summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
