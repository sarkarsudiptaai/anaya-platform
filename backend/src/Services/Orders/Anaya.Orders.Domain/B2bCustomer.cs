using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// A wholesale or franchise buyer, with a credit limit. The credit gate
/// (ATP-13) runs before any stock is reserved for a wholesale order: the
/// customer must be ACTIVE and the requested amount must fit inside the
/// unused limit. CreditUsed is reserved when a B2B order is confirmed and
/// released when a confirmed order is cancelled — payment collection is
/// Finance's job, so a delivered order keeps its credit reserved here.
/// </summary>
public sealed class B2bCustomer : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Blocked = "BLOCKED";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string LegalName { get; private set; } = string.Empty;
    public string? Gstin { get; private set; }
    public decimal CreditLimit { get; private set; }
    public decimal CreditUsed { get; private set; }
    public string? PaymentTerms { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private B2bCustomer()
    {
    }

    private B2bCustomer(string code, string legalName, string? gstin, decimal creditLimit,
        string? paymentTerms)
    {
        Id = Guid.NewGuid();
        Code = code;
        LegalName = legalName;
        Gstin = gstin;
        CreditLimit = creditLimit;
        PaymentTerms = paymentTerms;
    }

    public static Result<B2bCustomer> Create(string code, string legalName, string? gstin,
        decimal creditLimit, string? paymentTerms)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<B2bCustomer>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(legalName))
        {
            return Result<B2bCustomer>.Failure(Errors.Validation("LegalName is required."));
        }

        if (creditLimit < 0)
        {
            return Result<B2bCustomer>.Failure(Errors.Validation(
                "CreditLimit cannot be negative."));
        }

        return Result<B2bCustomer>.Success(new B2bCustomer(code.Trim(), legalName.Trim(),
            string.IsNullOrWhiteSpace(gstin) ? null : gstin.Trim(), creditLimit,
            string.IsNullOrWhiteSpace(paymentTerms) ? null : paymentTerms.Trim()));
    }

    public Result Update(string legalName, string? gstin, decimal creditLimit,
        string? paymentTerms)
    {
        if (string.IsNullOrWhiteSpace(legalName))
        {
            return Result.Failure(Errors.Validation("LegalName is required."));
        }

        if (creditLimit < 0)
        {
            return Result.Failure(Errors.Validation(
                "CreditLimit cannot be negative."));
        }

        if (creditLimit < CreditUsed)
        {
            return Result.Failure(Errors.Validation(
                $"CreditLimit cannot be lowered below the credit already used ({CreditUsed})."));
        }

        LegalName = legalName.Trim();
        Gstin = string.IsNullOrWhiteSpace(gstin) ? null : gstin.Trim();
        CreditLimit = creditLimit;
        PaymentTerms = string.IsNullOrWhiteSpace(paymentTerms) ? null : paymentTerms.Trim();
        return Result.Success();
    }

    public Result Block()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ACTIVE customer can be blocked (current status: {Status})."));
        }

        Status = Blocked;
        return Result.Success();
    }

    public Result Unblock()
    {
        if (Status != Blocked)
        {
            return Result.Failure(Errors.Validation(
                $"Only a BLOCKED customer can be unblocked (current status: {Status})."));
        }

        Status = Active;
        return Result.Success();
    }

    /// <summary>
    /// Reserves credit for a confirmed order. Fails when the customer is not
    /// ACTIVE or the reservation would exceed the limit.
    /// </summary>
    public Result ReserveCredit(decimal amount)
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot reserve credit for a {Status} customer."));
        }

        if (amount < 0)
        {
            return Result.Failure(Errors.Validation("Amount cannot be negative."));
        }

        if (CreditUsed + amount > CreditLimit)
        {
            return Result.Failure(Errors.Validation(
                $"Credit limit exceeded: used {CreditUsed} + requested {amount} " +
                $"is more than the limit {CreditLimit}."));
        }

        CreditUsed += amount;
        return Result.Success();
    }

    /// <summary>Releases credit reserved for a cancelled order.</summary>
    public Result ReleaseCredit(decimal amount)
    {
        if (amount < 0)
        {
            return Result.Failure(Errors.Validation("Amount cannot be negative."));
        }

        if (amount > CreditUsed)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot release {amount} of credit: only {CreditUsed} is used."));
        }

        CreditUsed -= amount;
        return Result.Success();
    }
}
