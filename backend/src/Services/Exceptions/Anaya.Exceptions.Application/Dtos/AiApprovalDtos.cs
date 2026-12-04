using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record AiApprovalResponse(Guid Id, Guid RecommendationId, Guid Approver,
    string Decision, string? Reason,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static AiApprovalResponse From(AiApproval e) => new(e.Id, e.RecommendationId,
        e.Approver, e.Decision, e.Reason, e.CreatedAt, e.UpdatedAt, e.Version);
}
