using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Infrastructure.Repositories;

/// <summary>
/// Idempotent inbox store over <c>inbox_events</c> (copied from Exceptions'
/// <c>EfInboxStore</c>). Returns false when the event id was already recorded,
/// so a redelivered event is a no-op. Uses the same DbContext as the handlers,
/// so the inbox row and the caller's changes commit in one transaction — the
/// caller saves, not this.
/// </summary>
public sealed class EfInboxStore(IntegrationDbContext context) : IInboxStore
{
    public async Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default)
    {
        var existing = await context.InboxEvents
            .FirstOrDefaultAsync(e => e.EventId == eventId, ct);
        if (existing is not null) return false;

        context.InboxEvents.Add(new InboxEvent
        {
            EventId = eventId,
            TenantId = tenantId,
            ReceivedAt = DateTimeOffset.UtcNow,
            ProcessedAt = DateTimeOffset.UtcNow,
            Status = "PROCESSED",
        });
        return true;
    }
}
