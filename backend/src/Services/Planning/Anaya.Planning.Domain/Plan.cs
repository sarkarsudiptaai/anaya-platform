using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// A sales, OTB or assortment plan for one period (and optionally one
/// store). The DDL carries no plan content — no targets, no lines, no
/// amounts — so none is invented here: a plan is the named, period-bound
/// record itself, and its approval is a recorded decision. An APPROVED
/// plan is never edited or deleted; a new period gets a new plan.
/// Period naming and the store list come from the master-data freeze
/// (see sql/14 header, TO CONFIRM) — nothing is seeded here.
/// </summary>
public sealed class Plan : IAuditable
{
    public const string Sales = "SALES";
    public const string Otb = "OTB";
    public const string Assortment = "ASSORTMENT";

    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string PlanType { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public Guid? StoreId { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Plan()
    {
    }

    private Plan(string planType, string period, Guid? storeId)
    {
        Id = Guid.NewGuid();
        PlanType = planType;
        Period = period;
        StoreId = storeId;
    }

    public static Result<Plan> Create(string planType, string period, Guid? storeId)
    {
        if (planType is not Sales and not Otb and not Assortment)
        {
            return Result<Plan>.Failure(Errors.Validation(
                "PlanType must be SALES, OTB or ASSORTMENT."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<Plan>.Failure(Errors.Validation("Period is required."));
        }

        return Result<Plan>.Success(new Plan(planType, period.Trim(), storeId));
    }

    /// <summary>Only the period and store are editable, and only while DRAFT.</summary>
    public Result Update(string period, Guid? storeId)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT plan can be updated."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result.Failure(Errors.Validation("Period is required."));
        }

        Period = period.Trim();
        StoreId = storeId;
        return Result.Success();
    }

    /// <summary>Approves the plan. An approved plan is never edited or deleted.</summary>
    public Result Approve()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT plan can be approved."));
        }

        Status = Approved;
        return Result.Success();
    }
}
