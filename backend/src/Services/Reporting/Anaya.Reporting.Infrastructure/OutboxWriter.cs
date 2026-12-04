using System.Text.Json;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// Writes an outbox row into the Mongo <c>outbox_events</c> collection.
/// Unlike the EF services there is no SaveChanges: the insert happens
/// immediately, in the caller's flow, so a handler writes its outbox rows
/// as it goes. The relay publishes them to exchange "anaya.events".
/// </summary>
public sealed class OutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ReportingDbContext _db;
    private readonly ITenantProvider _tenant;

    public OutboxWriter(ReportingDbContext db, ITenantProvider tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task AddAsync(string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        await _db.OutboxEvents.InsertOneAsync(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant.TenantId,
            AggregateType = aggregateType,
            AggregateId = aggregateId,
            EventType = eventType,
            Payload = JsonSerializer.Serialize(payload, Json),
            OccurredAt = DateTimeOffset.UtcNow,
            Status = "PENDING",
        }, cancellationToken: ct);
    }
}
