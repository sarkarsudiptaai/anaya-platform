using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>
/// A proposed price change that must be approved before it takes effect.
/// Flow: DRAFT → PENDING_APPROVAL → APPROVED → APPLIED, or → REJECTED.
/// A margin check that came back false blocks approval (R4 A06); a null
/// margin check means no cost data was available, so approval is the
/// approver's explicit decision and is recorded with their id.
/// </summary>
public sealed class PriceChangeRequest : IAuditable
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Applied = "APPLIED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public decimal? OldPrice { get; private set; }
    public decimal NewPrice { get; private set; }
    public string? Reason { get; private set; }
    public Guid? RequestedBy { get; private set; }
    public string Status { get; private set; } = Draft;
    public Guid? ApprovedBy { get; private set; }
    public bool? MarginCheckPassed { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PriceChangeRequest()
    {
            }

    private PriceChangeRequest(Guid skuId, decimal? oldPrice, decimal newPrice,
        string? reason, Guid? requestedBy, bool? marginCheckPassed)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        OldPrice = oldPrice;
        NewPrice = newPrice;
        Reason = reason;
        RequestedBy = requestedBy;
        MarginCheckPassed = marginCheckPassed;
    }

    public static Result<PriceChangeRequest> Create(Guid skuId, decimal? oldPrice, decimal newPrice,
        string? reason, Guid? requestedBy, bool? marginCheckPassed)
    {
        if (skuId == Guid.Empty)
        {
            return Result<PriceChangeRequest>.Failure(Errors.Validation("SkuId is required."));
        }

        if (newPrice <= 0)
        {
            return Result<PriceChangeRequest>.Failure(Errors.Validation("New price must be greater than zero."));
        }

        if (oldPrice is <= 0)
        {
            return Result<PriceChangeRequest>.Failure(Errors.Validation("Old price must be greater than zero when given."));
        }

        return Result<PriceChangeRequest>.Success(new PriceChangeRequest(skuId, oldPrice, newPrice,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), requestedBy, marginCheckPassed));
    }

    public Result Submit()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT request can be submitted (now {Status})."));
        }

        Status = PendingApproval;
        return Result.Success();
    }

    public Result Approve(Guid approverId, bool? marginCheckPassed)
    {
        if (Status != PendingApproval)
        {
            return Result.Failure(Errors.Validation($"Only a PENDING_APPROVAL request can be approved (now {Status})."));
        }

        var margin = marginCheckPassed ?? MarginCheckPassed;
        if (margin == false)
        {
            return Result.Failure(Errors.Validation("Margin check failed: a price change that breaks margin cannot be approved."));
        }

        MarginCheckPassed = margin;
        ApprovedBy = approverId;
        Status = Approved;
        return Result.Success();
    }

    public Result Reject()
    {
        if (Status != PendingApproval)
        {
            return Result.Failure(Errors.Validation($"Only a PENDING_APPROVAL request can be rejected (now {Status})."));
        }

        Status = Rejected;
        return Result.Success();
    }

    public Result Apply()
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation($"Only an APPROVED request can be applied (now {Status})."));
        }

        Status = Applied;
        return Result.Success();
    }
}
