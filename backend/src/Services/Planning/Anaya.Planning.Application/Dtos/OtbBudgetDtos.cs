using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreateOtbBudgetRequest(string Period, Guid? CategoryId,
    decimal BudgetAmount);

public sealed record UpdateOtbBudgetRequest(decimal BudgetAmount, Guid? CategoryId);

public sealed record RecordOtbSpendingRequest(decimal Amount);

public sealed record OtbBudgetResponse(Guid Id, string Period, Guid? CategoryId,
    decimal BudgetAmount, decimal SpentAmount,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OtbBudgetResponse From(OtbBudget e) => new(e.Id, e.Period,
        e.CategoryId, e.BudgetAmount, e.SpentAmount, e.CreatedAt, e.UpdatedAt,
        e.Version);
}
