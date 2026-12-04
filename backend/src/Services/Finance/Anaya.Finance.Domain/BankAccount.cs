using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One bank account used for settlement and reconciliation. Bank names,
/// account numbers and IFSC values come from the master-data freeze — the
/// DDL seeds nothing, and neither does this entity. Only the masked account
/// number is stored (never the full number). There are no children, so a
/// delete is unguarded; deactivation is the normal way to retire an
/// account that has settlements against it.
/// </summary>
public sealed class BankAccount : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string BankName { get; private set; } = string.Empty;
    public string AccountNumberMasked { get; private set; } = string.Empty;
    public string? Ifsc { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private BankAccount()
    {
    }

    private BankAccount(string bankName, string accountNumberMasked, string? ifsc)
    {
        Id = Guid.NewGuid();
        BankName = bankName;
        AccountNumberMasked = accountNumberMasked;
        Ifsc = ifsc;
    }

    public static Result<BankAccount> Create(string bankName, string accountNumberMasked,
        string? ifsc)
    {
        if (string.IsNullOrWhiteSpace(bankName))
        {
            return Result<BankAccount>.Failure(Errors.Validation("BankName is required."));
        }

        if (string.IsNullOrWhiteSpace(accountNumberMasked))
        {
            return Result<BankAccount>.Failure(Errors.Validation(
                "AccountNumberMasked is required."));
        }

        return Result<BankAccount>.Success(new BankAccount(bankName.Trim(),
            accountNumberMasked.Trim(), ifsc?.Trim()));
    }

    public Result Update(string bankName, string accountNumberMasked, string? ifsc)
    {
        if (string.IsNullOrWhiteSpace(bankName))
        {
            return Result.Failure(Errors.Validation("BankName is required."));
        }

        if (string.IsNullOrWhiteSpace(accountNumberMasked))
        {
            return Result.Failure(Errors.Validation("AccountNumberMasked is required."));
        }

        BankName = bankName.Trim();
        AccountNumberMasked = accountNumberMasked.Trim();
        Ifsc = ifsc?.Trim();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status == Active)
        {
            return Result.Failure(Errors.Validation("Bank account is already ACTIVE."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == Inactive)
        {
            return Result.Failure(Errors.Validation("Bank account is already INACTIVE."));
        }

        Status = Inactive;
        return Result.Success();
    }
}
