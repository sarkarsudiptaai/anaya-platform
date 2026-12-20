using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Planned physical stock count for a store on a date. Lifecycle:
/// DRAFT → IN_PROGRESS → COMPLETED → POSTED. Lines are recorded while the
/// count is IN_PROGRESS; completing it freezes the lines; posting it applies
/// every non-zero variance to the balance through ADJUSTMENT ledger rows
/// (the count itself, completed by a person, is the approval — posting does
/// not create separate StockAdjustment rows).
/// </summary>
public sealed class CycleCount : IAuditable
{
    public const string Draft = "DRAFT";
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";
    public const string Posted = "POSTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    public DateOnly CountDate { get; private set; }
    public string Status { get; private set; } = Draft;
    public Guid? CountedBy { get; private set; }
    public Guid? PostedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private CycleCount()
    {
    }

    private CycleCount(Guid storeId, DateOnly countDate, Guid? countedBy)
    {
        Id = Guid.NewGuid();
        StoreId = storeId;
        CountDate = countDate;
        CountedBy = countedBy;
    }

    public static Result<CycleCount> Create(Guid storeId, DateOnly countDate, Guid? countedBy)
    {
        if (storeId == Guid.Empty)
        {
            return Result<CycleCount>.Failure(Errors.Validation("StoreId is required."));
        }

        return Result<CycleCount>.Success(new CycleCount(storeId, countDate, countedBy));
    }

    public Result Start()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT count can be started (current status: {Status})."));
        }

        Status = InProgress;
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != InProgress)
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_PROGRESS count can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }

    public Result Post(Guid? postedBy = null)
    {
        PostedBy = postedBy;
        if (Status != Completed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a COMPLETED count can be posted (current status: {Status})."));
        }

        Status = Posted;
        return Result.Success();
    }
}
