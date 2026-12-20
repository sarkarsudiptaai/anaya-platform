using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One approved or draft budget per fiscal year and module. A budget is a
/// planning figure only: nothing in this service enforces spending against
/// it — the DDL states no enforcement rule, and none is invented here.
/// Fiscal-year naming and the module list come from the master-data freeze;
/// nothing is seeded. An approved budget is a frozen plan: it can no longer
/// be updated or deleted, only superseded by a new budget row.
/// </summary>
public sealed class Budget : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string FiscalYear { get; private set; } = string.Empty;
    public string Module { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string Status { get; private set; } = Draft;
    // Slice 12 minimal budget check (S-E10.5 descoped): WARN or BLOCK when a
    // check (PO/expense) would exceed the approved amount. No budget module.
    public const string Warn = "WARN";
    public const string Block = "BLOCK";
    public string CheckMode { get; private set; } = Warn;
    public Result SetCheckMode(string mode)
    {
        if (mode is not (Warn or Block))
            return Result.Failure(Errors.Validation("CheckMode must be WARN or BLOCK."));
        CheckMode = mode;
        return Result.Success();
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Budget()
    {
    }

    private Budget(string fiscalYear, string module, decimal amount)
    {
        Id = Guid.NewGuid();
        FiscalYear = fiscalYear;
        Module = module;
        Amount = amount;
    }

    public static Result<Budget> Create(string fiscalYear, string module, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(fiscalYear))
        {
            return Result<Budget>.Failure(Errors.Validation("FiscalYear is required."));
        }

        if (string.IsNullOrWhiteSpace(module))
        {
            return Result<Budget>.Failure(Errors.Validation("Module is required."));
        }

        if (amount <= 0)
        {
            return Result<Budget>.Failure(Errors.Validation("Amount must be positive."));
        }

        return Result<Budget>.Success(new Budget(fiscalYear.Trim(), module.Trim(), amount));
    }

    public Result Update(string fiscalYear, string module, decimal amount)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT budget can be updated."));
        }

        if (string.IsNullOrWhiteSpace(fiscalYear))
        {
            return Result.Failure(Errors.Validation("FiscalYear is required."));
        }

        if (string.IsNullOrWhiteSpace(module))
        {
            return Result.Failure(Errors.Validation("Module is required."));
        }

        if (amount <= 0)
        {
            return Result.Failure(Errors.Validation("Amount must be positive."));
        }

        FiscalYear = fiscalYear.Trim();
        Module = module.Trim();
        Amount = amount;
        return Result.Success();
    }

    public Result Approve()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT budget can be approved."));
        }

        Status = Approved;
        return Result.Success();
    }
}
