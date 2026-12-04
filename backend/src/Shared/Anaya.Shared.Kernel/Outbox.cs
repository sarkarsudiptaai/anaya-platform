namespace Anaya.Shared.Kernel;

public sealed class OutboxEvent
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string AggregateType { get; set; } = "";
    public Guid AggregateId { get; set; }
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public string Status { get; set; } = "PENDING";
}

public sealed class InboxEvent
{
    public string EventId { get; set; } = "";
    public Guid TenantId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string Status { get; set; } = "RECEIVED";
}

public interface IOutboxWriter
{
    Task AddAsync(string aggregateType, Guid aggregateId, string eventType, object payload, CancellationToken ct = default);
}
