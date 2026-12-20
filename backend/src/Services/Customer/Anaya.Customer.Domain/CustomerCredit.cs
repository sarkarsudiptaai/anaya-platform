using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// Slice 10 Part A — udhaar: the customer credit account (limit, balance
/// due) lives in Customer, consumed by till linking in Part B (S-E13.5).
/// Boundary: the Finance receivable posting/GL is Slice 12; this account
/// is the operational limit/balance truth the till checks, fail-closed —
/// unknown customer, no account, blocked account, or a debit beyond the
/// limit all refuse. Version is the EF concurrency token.
/// </summary>
public sealed class CustomerCreditAccount : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Blocked = "BLOCKED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public decimal CreditLimit { get; private set; }
    public decimal BalanceDue { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset? LastDebitAt { get; private set; }
    public DateTimeOffset? LastPaymentAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    public decimal AvailableCredit => Math.Max(0m, CreditLimit - BalanceDue);

    private CustomerCreditAccount()
    {
    }

    public static Result<CustomerCreditAccount> Create(Guid customerId, decimal creditLimit)
    {
        if (customerId == Guid.Empty)
        {
            return Result<CustomerCreditAccount>.Failure(Errors.Validation(
                "CustomerId is required."));
        }

        if (creditLimit < 0)
        {
            return Result<CustomerCreditAccount>.Failure(Errors.Validation(
                "CreditLimit must not be negative."));
        }

        return Result<CustomerCreditAccount>.Success(new CustomerCreditAccount
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            CreditLimit = creditLimit,
            BalanceDue = 0m,
            Status = Active,
        });
    }

    /// <summary>Manager-set limit. Lowering below the balance is allowed
    /// (it blocks new debits) but never silently writes off the due.</summary>
    public Result SetLimit(decimal creditLimit)
    {
        if (creditLimit < 0)
        {
            return Result.Failure(Errors.Validation("CreditLimit must not be negative."));
        }

        CreditLimit = creditLimit;
        return Result.Success();
    }

    public Result Debit(decimal amount, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            return Result.Failure(Errors.Validation("Debit amount must be positive."));
        }

        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                "Udhaar account is BLOCKED; credit sale refused."));
        }

        if (BalanceDue + amount > CreditLimit)
        {
            return Result.Failure(Errors.Validation(
                $"Credit limit exceeded: due {BalanceDue} + {amount} > limit {CreditLimit}."));
        }

        BalanceDue += amount;
        LastDebitAt = now;
        return Result.Success();
    }

    /// <summary>Repayment. Overpayment is refused fail-closed (no silent
    /// customer advance balance in this slice).</summary>
    public Result Repay(decimal amount, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            return Result.Failure(Errors.Validation("Repayment amount must be positive."));
        }

        if (amount > BalanceDue)
        {
            return Result.Failure(Errors.Validation(
                $"Repayment {amount} exceeds balance due {BalanceDue}."));
        }

        BalanceDue -= amount;
        LastPaymentAt = now;
        return Result.Success();
    }

    /// <summary>Void reversal of a credit debit: reduces the due without
    /// the overpayment guard tripping on partial repayments — capped at
    /// the current due, returns what was actually reversed.</summary>
    public decimal ReverseDebit(decimal amount, DateTimeOffset now)
    {
        var reversed = Math.Min(BalanceDue, Math.Max(amount, 0m));
        BalanceDue -= reversed;
        LastPaymentAt = now;
        return reversed;
    }

    /// <summary>Merge: account follows the survivor when they have none.</summary>
    public void ReassignTo(Guid customerId) => CustomerId = customerId;

    /// <summary>Merge when both have accounts: survivor absorbs the due
    /// (limit unchanged — may exceed it, which blocks new debits).</summary>
    public void AbsorbMerge(decimal balanceIn) => BalanceDue += balanceIn;

    public decimal ZeroForMerge()
    {
        var moved = BalanceDue;
        BalanceDue = 0m;
        Status = Blocked;
        return moved;
    }

    public Result Block()
    {
        Status = Blocked;
        return Result.Success();
    }

    public Result Unblock()
    {
        Status = Active;
        return Result.Success();
    }
}

/// <summary>
/// Append-only udhaar ledger. DEBIT rows carry a due date and a remaining
/// amount projection that repayments allocate FIFO (oldest due first) —
/// that allocation is what the ageing query buckets. Amount/history never
/// change; only RemainingAmount moves. Idempotency key unique per tenant
/// when present.
/// </summary>
public sealed class CustomerCreditTransaction : IHasTenant, IHasCreatedAt
{
    public const string Debit = "DEBIT";
    public const string Repayment = "REPAYMENT";
    public const string Reversal = "REVERSAL";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CreditAccountId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? SaleId { get; private set; }
    public string TxnType { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public decimal RemainingAmount { get; private set; }
    public decimal BalanceAfter { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    private CustomerCreditTransaction()
    {
    }

    public static Result<CustomerCreditTransaction> Create(Guid creditAccountId,
        Guid customerId, Guid? saleId, string txnType, decimal amount,
        decimal balanceAfter, DateOnly? dueDate, string? idempotencyKey, string? reason)
    {
        if (creditAccountId == Guid.Empty || customerId == Guid.Empty)
        {
            return Result<CustomerCreditTransaction>.Failure(Errors.Validation(
                "CreditAccountId and CustomerId are required."));
        }

        if (txnType is not (Debit or Repayment or Reversal) || amount <= 0)
        {
            return Result<CustomerCreditTransaction>.Failure(Errors.Validation(
                "TxnType must be DEBIT/REPAYMENT/REVERSAL with a positive amount."));
        }

        return Result<CustomerCreditTransaction>.Success(new CustomerCreditTransaction
        {
            Id = Guid.NewGuid(),
            CreditAccountId = creditAccountId,
            CustomerId = customerId,
            SaleId = saleId,
            TxnType = txnType,
            Amount = amount,
            RemainingAmount = txnType == Debit ? amount : 0m,
            BalanceAfter = balanceAfter,
            DueDate = dueDate,
            IdempotencyKey = idempotencyKey?.Trim(),
            Reason = reason?.Trim(),
        });
    }

    /// <summary>Merge: open debits follow the survivor account.</summary>
    public void ReassignTo(Guid creditAccountId, Guid customerId)
    {
        CreditAccountId = creditAccountId;
        CustomerId = customerId;
    }

    /// <summary>FIFO allocation of a repayment/reversal against this debit;
    /// returns how much was allocated.</summary>
    public decimal Allocate(decimal amount)
    {
        var allocated = Math.Min(RemainingAmount, Math.Max(amount, 0m));
        RemainingAmount -= allocated;
        return allocated;
    }
}
