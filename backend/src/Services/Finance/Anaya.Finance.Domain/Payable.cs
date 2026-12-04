using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// An amount owed to a supplier. SupplierId and InvoiceId live in the
/// Procurement service — plain uuids, no cross-service FK, and never
/// validated against Procurement's tables from here. The status is driven
/// by payments (OPEN → PARTIAL → PAID) and by the overdue sweep
/// (OPEN/PARTIAL past due date → OVERDUE). A payable is a financial
/// document: it is never deleted. Amount and due date are editable only
/// while OPEN — changing them after a partial payment would corrupt the
/// outstanding amount.
/// </summary>
public sealed class Payable : IAuditable
{
    public const string Open = "OPEN";
    public const string Partial = "PARTIAL";
    public const string Paid = "PAID";
    public const string Overdue = "OVERDUE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SupplierId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly DueDate { get; private set; }
    public string Status { get; private set; } = Open;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Payable()
    {
    }

    private Payable(Guid supplierId, Guid invoiceId, decimal amount, DateOnly dueDate)
    {
        Id = Guid.NewGuid();
        SupplierId = supplierId;
        InvoiceId = invoiceId;
        Amount = amount;
        DueDate = dueDate;
    }

    public static Result<Payable> Create(Guid supplierId, Guid invoiceId, decimal amount,
        DateOnly dueDate)
    {
        if (supplierId == Guid.Empty)
        {
            return Result<Payable>.Failure(Errors.Validation("SupplierId is required."));
        }

        if (invoiceId == Guid.Empty)
        {
            return Result<Payable>.Failure(Errors.Validation("InvoiceId is required."));
        }

        if (amount <= 0)
        {
            return Result<Payable>.Failure(Errors.Validation("Amount must be positive."));
        }

        if (dueDate == default)
        {
            return Result<Payable>.Failure(Errors.Validation("DueDate is required."));
        }

        return Result<Payable>.Success(new Payable(supplierId, invoiceId, amount, dueDate));
    }

    public Result Update(decimal amount, DateOnly dueDate)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN payable can be updated."));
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
    /// against this payable, including from OVERDUE — a late payment still
    /// moves it to PARTIAL or PAID.
    /// </summary>
    public Result ApplyPayment(decimal totalPaid)
    {
        if (totalPaid < 0 || totalPaid > Amount)
        {
            return Result.Failure(Errors.Validation(
                "Total paid must be between 0 and the payable amount."));
        }

        Status = totalPaid == Amount ? Paid
            : totalPaid > 0 ? Partial
            : Open;
        return Result.Success();
    }

    /// <summary>Sweep: an OPEN or PARTIAL payable past its due date is OVERDUE.</summary>
    public Result MarkOverdue()
    {
        if (Status is not Open and not Partial)
        {
            return Result.Failure(Errors.Validation(
                "Only an OPEN or PARTIAL payable can be marked OVERDUE."));
        }

        Status = Overdue;
        return Result.Success();
    }
}
