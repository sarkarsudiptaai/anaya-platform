namespace Anaya.Procurement.Application.Repositories;

/// <summary>Idempotent inbox store over <c>inbox_events</c> (Slice 7: first
/// Procurement consumer — offline RECEIVE_DRAFT). False = already recorded,
/// redelivery is a no-op. Caller saves; inbox + changes commit together.</summary>
public interface IInboxStore
{
    Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default);
}
