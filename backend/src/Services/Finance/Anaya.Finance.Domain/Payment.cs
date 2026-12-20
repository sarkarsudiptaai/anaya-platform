using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One payment against exactly one payable or one receivable. The DDL
/// CHECK requires at least one side set; this entity requires exactly one —
/// a payment against both at once makes no sense, and a payment against
/// neither is not a payment. A payment is a record, not a document with a
/// lifecycle: it has no status column, it is never edited and never
/// deleted. The outstanding-amount cap (a payment cannot exceed what is
/// still owed) is enforced in the handler, which sums the existing payments
/// — this entity only enforces the shape of one payment.
/// </summary>
public sealed class Payment : IAuditable
{
    public const string Cash = "CASH";
    public const string Bank = "BANK";
    public const string Upi = "UPI";
    public const string Card = "CARD";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? PayableId { get; private set; }
    public Guid? ReceivableId { get; private set; }
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public DateTimeOffset PaidAt { get; private set; }
    public string? Reference { get; private set; }
    /// <summary>Slice 12 minimal TDS deduction (descoped module): Amount is
    /// gross applied to the payable; NetPaid is what left the bank/cash.</summary>
    public decimal TdsAmount { get; private set; }
    public decimal NetPaid => Amount - TdsAmount;
    public void SetTds(decimal tdsAmount) => TdsAmount = tdsAmount;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Payment()
    {
    }

    private Payment(Guid? payableId, Guid? receivableId, decimal amount, string method,
        DateTimeOffset paidAt, string? reference)
    {
        Id = Guid.NewGuid();
        PayableId = payableId;
        ReceivableId = receivableId;
        Amount = amount;
        Method = method;
        PaidAt = paidAt;
        Reference = reference;
    }

    public static Result<Payment> Create(Guid? payableId, Guid? receivableId,
        decimal amount, string method, DateTimeOffset paidAt, string? reference)
    {
        if ((payableId.HasValue) == (receivableId.HasValue))
        {
            return Result<Payment>.Failure(Errors.Validation(
                "A payment must apply to exactly one payable or one receivable."));
        }

        if (amount <= 0)
        {
            return Result<Payment>.Failure(Errors.Validation("Amount must be positive."));
        }

        if (method is not Cash and not Bank and not Upi and not Card)
        {
            return Result<Payment>.Failure(Errors.Validation(
                "Method must be CASH, BANK, UPI or CARD."));
        }

        if (paidAt == default)
        {
            return Result<Payment>.Failure(Errors.Validation("PaidAt is required."));
        }

        return Result<Payment>.Success(new Payment(payableId, receivableId, amount,
            method, paidAt, reference?.Trim()));
    }
}
