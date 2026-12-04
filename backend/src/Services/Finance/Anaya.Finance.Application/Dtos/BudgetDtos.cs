using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateBudgetRequest(string FiscalYear, string Module, decimal Amount);

public sealed record UpdateBudgetRequest(string FiscalYear, string Module, decimal Amount);

public sealed record BudgetResponse(Guid Id, string FiscalYear, string Module,
    decimal Amount, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static BudgetResponse From(Budget e) => new(e.Id, e.FiscalYear, e.Module,
        e.Amount, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
