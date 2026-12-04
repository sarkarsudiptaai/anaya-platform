using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// An open-to-buy budget for one period and (optionally) one category.
/// A budget is a planning figure only: the DDL carries no cap and no
/// enforcement rule, so none is invented here — spending past the budget
/// is recorded, not refused. <c>SpentAmount</c> is updated only through
/// <c>RecordSpending</c>, never typed directly.
/// </summary>
public sealed class OtbBudget : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Period { get; private set; } = string.Empty;
    public Guid? CategoryId { get; private set; }
    public decimal BudgetAmount { get; private set; }
    public decimal SpentAmount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private OtbBudget()
    {
    }

    private OtbBudget(string period, Guid? categoryId, decimal budgetAmount)
    {
        Id = Guid.NewGuid();
        Period = period;
        CategoryId = categoryId;
        BudgetAmount = budgetAmount;
        SpentAmount = 0;
    }

    public static Result<OtbBudget> Create(string period, Guid? categoryId,
        decimal budgetAmount)
    {
        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<OtbBudget>.Failure(Errors.Validation("Period is required."));
        }

        if (budgetAmount < 0)
        {
            return Result<OtbBudget>.Failure(Errors.Validation(
                "BudgetAmount cannot be negative."));
        }

        return Result<OtbBudget>.Success(
            new OtbBudget(period.Trim(), categoryId, budgetAmount));
    }

    /// <summary>Changes the budget amount and/or category. Spending so far is untouched.</summary>
    public Result Update(decimal budgetAmount, Guid? categoryId)
    {
        if (budgetAmount < 0)
        {
            return Result.Failure(Errors.Validation(
                "BudgetAmount cannot be negative."));
        }

        BudgetAmount = budgetAmount;
        CategoryId = categoryId;
        return Result.Success();
    }

    /// <summary>Adds spending against the budget. No cap is enforced — the DDL carries none.</summary>
    public Result RecordSpending(decimal amount)
    {
        if (amount < 0)
        {
            return Result.Failure(Errors.Validation(
                "Amount cannot be negative."));
        }

        SpentAmount += amount;
        return Result.Success();
    }
}
