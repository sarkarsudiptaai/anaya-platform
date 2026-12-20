using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// An amount owed by a B2B customer. B2bCustomerId and OrderId live in the
/// Orders service — plain uuids, no cross-service FK, and never validated
/// against Orders' tables from here. This is where the B2B credit reserve
/// from Orders settles: confirming an order reserves credit against the
/// customer's limit, and the invoice settlement against that reserve lands
/// here as a receivable with payments against it. Same lifecycle as
/// <see cref="Payable"/>: OPEN → PARTIAL → PAID by payments, OVERDUE by
/// the sweep. A receivable is a financial document: it is never deleted.
/// </summary>
public sealed class Receivable : IAuditable
{
    public const string Open = "OPEN";
    public const string Partial = "PARTIAL";
    public const string Paid = "PAID";
    public const string Overdue = "OVERDUE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? B2bCustomerId { get; private set; }
    public Guid? OrderId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly DueDate { get; private set; }
    public string Status { get; private set; } = Open;
    // Slice 12: UDHAAR (retail customer credit) vs B2B; CustomerId is the
    // phone-first retail customer for udhaar, plain uuid across services.
    public const string KindB2b = "B2B";
    public const string KindUdhaar = "UDHAAR";
    public string Kind { get; private set; } = KindB2b;
    public Guid? CustomerId { get; private set; }
    public void SetKind(string kind, Guid? customerId)
    {
        Kind = kind; CustomerId = customerId;
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Receivable()
    {
    }

    private Receivable(Guid? b2bCustomerId, Guid? orderId, decimal amount, DateOnly dueDate)
    {
        Id = Guid.NewGuid();
        B2bCustomerId = b2bCustomerId;
        OrderId = orderId;
        Amount = amount;
        DueDate = dueDate;
    }

    public static Result<Receivable> Create(Guid? b2bCustomerId, Guid? orderId,
        decimal amount, DateOnly dueDate)
    {
        if (amount <= 0)
        {
            return Result<Receivable>.Failure(Errors.Validation("Amount must be positive."));
        }

        if (dueDate == default)
        {
            return Result<Receivable>.Failure(Errors.Validation("DueDate is required."));
        }

        return Result<Receivable>.Success(new Receivable(b2bCustomerId, orderId,
            amount, dueDate));
    }

    public Result Update(decimal amount, DateOnly dueDate)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN receivable can be updated."));
        }

        if (amount <= 0)
        {
            return Result.Failure(Errors.Validation("Amount must be positive."));
        }

        if (dueDate == default)
        {
            return Result.Failure(Errors.Validation("DueDate is required."));
        }

        Amount = amount;
        DueDate = dueDate;
        return Result.Success();
    }

    /// <summary>
    /// Recomputes the status from the total paid so far, as supplied by the
    /// handler (which sums the payment rows). Called after every payment
    /// against this receivable, including from OVERDUE.
    /// </summary>
    public Result ApplyPayment(decimal totalPaid)
    {
        if (totalPaid < 0 || totalPaid > Amount)
        {
            return Result.Failure(Errors.Validation(
                "Total paid must be between 0 and the receivable amount."));
        }

        Status = totalPaid == Amount ? Paid
            : totalPaid > 0 ? Partial
            : Open;
        return Result.Success();
    }

    /// <summary>Sweep: an OPEN or PARTIAL receivable past its due date is OVERDUE.</summary>
    public Result MarkOverdue()
    {
        if (Status is not Open and not Partial)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or PARTIAL receivable can be marked OVERDUE."));
        }

        Status = Overdue;
        return Result.Success();
    }
}
