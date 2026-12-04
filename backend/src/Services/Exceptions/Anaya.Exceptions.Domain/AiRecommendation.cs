using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// An AI recommendation that would change stock, price, payment or
/// financial records (AI01–AI07). AI never posts directly: the
/// recommendation is a proposal with a status, and a person's approval
/// creates a follow-on document only — the recommendation itself never
/// applies anything. Lifecycle: PENDING → APPROVED → EXECUTED, or PENDING
/// → REJECTED. Approval and rejection are recorded decisions (see
/// <see cref="AiApproval"/>); the recommendation never moves itself.
/// EXECUTED is recorded by the system that created the follow-on document,
/// not by this service inventing the follow-on. The payload is the
/// recommendation's JSON document (the caller's contract — the Domain
/// never parses JSON). Confidence is a percentage, 0–100; the DDL carries
/// no scale for it, so the percentage reading is a documented assumption,
/// TO CONFIRM at Phase 7.
/// </summary>
public sealed class AiRecommendation : IAuditable
{
    public const string Stock = "STOCK";
    public const string Price = "PRICE";
    public const string Payment = "PAYMENT";
    public const string Finance = "FINANCE";

    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Executed = "EXECUTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string RecommendationType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public decimal? Confidence { get; private set; }
    public string Status { get; private set; } = Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private AiRecommendation()
    {
    }

    private AiRecommendation(string recommendationType, Guid entityId,
        string payload, decimal? confidence)
    {
        Id = Guid.NewGuid();
        RecommendationType = recommendationType;
        EntityId = entityId;
        Payload = payload;
        Confidence = confidence;
    }

    public static Result<AiRecommendation> Create(string recommendationType,
        Guid entityId, string payload, decimal? confidence)
    {
        if (recommendationType is not Stock and not Price and not Payment
            and not Finance)
        {
            return Result<AiRecommendation>.Failure(Errors.Validation(
                "RecommendationType must be STOCK, PRICE, PAYMENT or FINANCE."));
        }

        if (entityId == Guid.Empty)
        {
            return Result<AiRecommendation>.Failure(Errors.Validation(
                "EntityId is required."));
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            return Result<AiRecommendation>.Failure(Errors.Validation(
                "Payload is required."));
        }

        if (confidence is < 0 or > 100)
        {
            return Result<AiRecommendation>.Failure(Errors.Validation(
                "Confidence must be between 0 and 100."));
        }

        return Result<AiRecommendation>.Success(new AiRecommendation(
            recommendationType, entityId, payload, confidence));
    }

    /// <summary>Records a person's approval. The approval row itself is created by the handler.</summary>
    public Result Approve()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING recommendation can be approved."));
        }

        Status = Approved;
        return Result.Success();
    }

    /// <summary>Records a person's rejection. The approval row itself is created by the handler.</summary>
    public Result Reject()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING recommendation can be rejected."));
        }

        Status = Rejected;
        return Result.Success();
    }

    /// <summary>
    /// Records that the follow-on document was created (by the system that
    /// created it, through this API). Only an APPROVED recommendation can
    /// be executed — an unapproved proposal never takes effect.
    /// </summary>
    public Result MarkExecuted()
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation(
                "Only an APPROVED recommendation can be marked EXECUTED."));
        }

        Status = Executed;
        return Result.Success();
    }
}
