using System.Text.Json;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Infrastructure;

/// <summary>
/// Writes an outbox row in the caller's transaction. It never calls SaveChanges:
/// the calling handler saves, so the entity change and the event commit or roll back together.
/// </summary>
public sealed class PricingOutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PricingDbContext _db;
    private readonly ITenantProvider _tenant;

    public PricingOutboxWriter(PricingDbContext db, ITenantProvider tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public Task AddAsync(string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        _db.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant.TenantId,
            AggregateType = aggregateType,
            AggregateId = aggregateId,
            EventType = eventType,
            Payload = JsonSerializer.Serialize(payload, Json),
            OccurredAt = DateTimeOffset.UtcNow,
            Status = "PENDING",
        });
        return Task.CompletedTask;
    }
}
