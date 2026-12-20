using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One ledger-head row. Money only — no stock quantities. D-4 FROZEN
/// (Babi, 2026-12-20): built-in simple traditional books are the book of
/// record; Slice 12 auto-creates flat traditional heads (no hierarchy)
/// and external accounting connects via import/export only. Code is unique per
/// tenant. The account type is set at creation and never changes — it is
/// the account's nature, not an editable label. Parent is set at creation;
/// there is no reparenting (moving an account would rewrite the history of
/// every posting under it).
/// </summary>
public sealed class GlAccount : IAuditable
{
    public const string Asset = "ASSET";
    public const string Liability = "LIABILITY";
    public const string Equity = "EQUITY";
    public const string Revenue = "REVENUE";
    public const string Expense = "EXPENSE";

    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string AccountType { get; private set; } = string.Empty;
    public Guid? ParentId { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private GlAccount()
    {
    }

    private GlAccount(string code, string name, string accountType, Guid? parentId)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        AccountType = accountType;
        ParentId = parentId;
    }

    public static Result<GlAccount> Create(string code, string name, string accountType,
        Guid? parentId)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<GlAccount>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<GlAccount>.Failure(Errors.Validation("Name is required."));
        }

        if (accountType is not Asset and not Liability and not Equity
            and not Revenue and not Expense)
        {
            return Result<GlAccount>.Failure(Errors.Validation(
                "AccountType must be ASSET, LIABILITY, EQUITY, REVENUE or EXPENSE."));
        }

        return Result<GlAccount>.Success(new GlAccount(code.Trim(), name.Trim(),
            accountType, parentId));
    }

    /// <summary>Only the name is editable; the type is set at creation.</summary>
    public Result Update(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        Name = name.Trim();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status == Active)
        {
            return Result.Failure(Errors.Validation("GL account is already ACTIVE."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == Inactive)
        {
            return Result.Failure(Errors.Validation("GL account is already INACTIVE."));
        }

        Status = Inactive;
        return Result.Success();
    }
}
