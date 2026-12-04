using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure.Repositories;

/// <summary>
/// Idempotent inbox store over the Mongo <c>inbox_events</c> collection.
/// Returns false when the event id was already recorded, so a redelivered
/// event is a no-op. The insert is the atomic guard: <c>eventId</c> carries a
/// unique index, so a concurrent duplicate fails with a duplicate-key error
/// and this returns false instead of recording twice. Unlike the EF services
/// there is no SaveChanges — the insert happens immediately, so the inbox row
/// is written before the handler's value upserts (best-effort consistency;
/// a standalone mongod has no multi-document transactions).
/// </summary>
public sealed class MongoInboxStore : IInboxStore
{
    private readonly ReportingDbContext _db;

    public MongoInboxStore(ReportingDbContext db)
    {
        _db = db;
    }

    public async Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            await _db.InboxEvents.InsertOneAsync(new InboxEvent
            {
                EventId = eventId,
                TenantId = tenantId,
                ReceivedAt = DateTimeOffset.UtcNow,
                ProcessedAt = DateTimeOffset.UtcNow,
                Status = "PROCESSED",
            }, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }
}
