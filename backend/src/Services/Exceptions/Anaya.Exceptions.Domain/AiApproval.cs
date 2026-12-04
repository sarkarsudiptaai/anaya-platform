using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// A human approval decision on an AI recommendation. A decision is a
/// recorded decision: once created it is never edited and never deleted.
/// One decision per recommendation — the recommendation only leaves PENDING
/// once, so a second decision is refused by the handler (the recommendation
/// is no longer PENDING). The approver is the person who decided (the JWT
/// sub claim, passed in by the caller).
/// </summary>
public sealed class AiApproval : IAuditable
{
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid RecommendationId { get; private set; }
    public Guid Approver { get; private set; }
    public string Decision { get; private set; } = string.Empty;
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private AiApproval()
    {
    }

    private AiApproval(Guid recommendationId, Guid approver, string decision,
        string? reason)
    {
        Id = Guid.NewGuid();
        RecommendationId = recommendationId;
        Approver = approver;
        Decision = decision;
        Reason = reason;
    }

    public static Result<AiApproval> Create(Guid recommendationId, Guid approver,
        string decision, string? reason)
    {
        if (recommendationId == Guid.Empty)
        {
            return Result<AiApproval>.Failure(Errors.Validation(
                "RecommendationId is required."));
        }

        if (approver == Guid.Empty)
        {
            return Result<AiApproval>.Failure(Errors.Validation(
                "Approver is required."));
        }

        if (decision is not Approved and not Rejected)
        {
            return Result<AiApproval>.Failure(Errors.Validation(
                "Decision must be APPROVED or REJECTED."));
        }

        return Result<AiApproval>.Success(new AiApproval(
            recommendationId, approver, decision,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()));
    }
}
