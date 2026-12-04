using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record CreateAnomalyEventRequest(string RuleCode, string EntityType,
    Guid EntityId, string? Severity, string? Payload);

public sealed record AnomalyEventResponse(Guid Id, string RuleCode, string EntityType,
    Guid EntityId, string Severity, string Payload, string Status,
    DateTimeOffset DetectedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version)
{
    public static AnomalyEventResponse From(AnomalyEvent e) => new(e.Id, e.RuleCode,
        e.EntityType, e.EntityId, e.Severity, e.Payload, e.Status, e.DetectedAt,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
