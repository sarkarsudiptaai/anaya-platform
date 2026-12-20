using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One day-end / payment settlement run and its outcome. The DDL gives a
/// settlement no line items and no link to payments, so completion is a
/// recorded decision, not a computed one: the amount is recorded as
/// entered, and nothing in this service can prove the run's items were
/// fully paid — that check belongs to the caller that assembled the run
/// (or to a later settlement-lines design, which the DDL does not define
/// and is not invented here). Reconciled is a flag set only on a COMPLETED
/// settlement, once the run has been matched against the bank statement.
/// </summary>
public sealed class Settlement : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Completed = "COMPLETED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public DateOnly SettlementDate { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string Status { get; private set; } = Draft;
    public bool Reconciled { get; private set; }
    // Slice 12 settlement queue: where the settlement came from (POS day
    // close, COD, courier, card/UPI batch) and what was expected vs received.
    public string? SourceType { get; private set; }
    public Guid? SourceId { get; private set; }
    public string? Reference { get; private set; }
    public decimal? ExpectedAmount { get; private set; }
    public decimal ShortageAmount => ExpectedAmount.HasValue
        ? Math.Max(0m, ExpectedAmount.Value - Amount) : 0m;
    public void SetSource(string? sourceType, Guid? sourceId, string? reference,
        decimal? expectedAmount)
    {
        SourceType = sourceType; SourceId = sourceId;
        Reference = reference?.Trim(); ExpectedAmount = expectedAmount;
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Settlement()
    {
    }

    private Settlement(DateOnly settlementDate, string method, decimal amount)
    {
        Id = Guid.NewGuid();
        SettlementDate = settlementDate;
        Method = method;
        Amount = amount;
    }

    public static Result<Settlement> Create(DateOnly settlementDate, string method,
        decimal amount)
    {
        if (settlementDate == default)
        {
            return Result<Settlement>.Failure(Errors.Validation("SettlementDate is required."));
        }

        if (string.IsNullOrWhiteSpace(method))
        {
            return Result<Settlement>.Failure(Errors.Validation("Method is required."));
        }

        if (amount < 0)
        {
            return Result<Settlement>.Failure(Errors.Validation("Amount cannot be negative."));
        }

        return Result<Settlement>.Success(new Settlement(settlementDate, method.Trim(),
            amount));
    }

    public Result Complete()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT settlement can be completed."));
        }

        Status = Completed;
        return Result.Success();
    }

    public Result Fail()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT settlement can be marked FAILED."));
        }

        Status = Failed;
        return Result.Success();
    }

    public Result MarkReconciled()
    {
        if (Status != Completed)
        {
            return Result.Failure(Errors.Validation(
                "Only a COMPLETED settlement can be reconciled."));
        }

        if (Reconciled)
        {
            return Result.Failure(Errors.Validation("Settlement is already reconciled."));
        }

        Reconciled = true;
        return Result.Success();
    }
}
