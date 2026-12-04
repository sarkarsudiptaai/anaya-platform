using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>
/// An invoice received from a supplier. Lifecycle: RECEIVED → MATCHED (3-way
/// match clean) or MISMATCHED (variance found; blocks payment until a person
/// resolves it) → APPROVED → PAID. The APPROVED status is this service's
/// record that payment is authorised; the money movement itself is Finance's.
/// </summary>
public sealed class SupplierInvoice : IAuditable
{
    public const string Received = "RECEIVED";
    public const string Matched = "MATCHED";
    public const string Mismatched = "MISMATCHED";
    public const string Approved = "APPROVED";
    public const string Paid = "PAID";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public Guid SupplierId { get; private set; }
    public Guid? PoId { get; private set; }
    public DateOnly InvoiceDate { get; private set; }
    public decimal Amount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public string Status { get; private set; } = Received;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SupplierInvoice()
    {
    }

    private SupplierInvoice(string invoiceNumber, Guid supplierId, Guid? poId,
        DateOnly invoiceDate, decimal amount, decimal taxAmount)
    {
        Id = Guid.NewGuid();
        InvoiceNumber = invoiceNumber;
        SupplierId = supplierId;
        PoId = poId;
        InvoiceDate = invoiceDate;
        Amount = amount;
        TaxAmount = taxAmount;
    }

    public static Result<SupplierInvoice> Create(string invoiceNumber, Guid supplierId, Guid? poId,
        DateOnly invoiceDate, decimal amount, decimal taxAmount)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return Result<SupplierInvoice>.Failure(Errors.Validation("Invoice number is required."));
        }

        if (supplierId == Guid.Empty)
        {
            return Result<SupplierInvoice>.Failure(Errors.Validation("SupplierId is required."));
        }

        if (invoiceDate == default)
        {
            return Result<SupplierInvoice>.Failure(Errors.Validation("InvoiceDate is required."));
        }

        if (amount < 0)
        {
            return Result<SupplierInvoice>.Failure(Errors.Validation("Amount cannot be negative."));
        }

        if (taxAmount < 0)
        {
            return Result<SupplierInvoice>.Failure(Errors.Validation("TaxAmount cannot be negative."));
        }

        return Result<SupplierInvoice>.Success(new SupplierInvoice(invoiceNumber.Trim(), supplierId,
            poId, invoiceDate, amount, taxAmount));
    }

    public Result MarkMatched()
    {
        if (Status is not (Received or Mismatched))
        {
            return Result.Failure(Errors.Validation($"Invoice cannot move to MATCHED from {Status}."));
        }

        Status = Matched;
        return Result.Success();
    }

    public Result MarkMismatched()
    {
        if (Status is not (Received or Mismatched))
        {
            return Result.Failure(Errors.Validation($"Invoice cannot move to MISMATCHED from {Status}."));
        }

        Status = Mismatched;
        return Result.Success();
    }

    public Result Approve()
    {
        if (Status is not (Matched or Mismatched))
        {
            return Result.Failure(Errors.Validation($"Only a MATCHED or MISMATCHED invoice can be approved (current status: {Status})."));
        }

        Status = Approved;
        return Result.Success();
    }

    public Result MarkPaid()
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation($"Only an APPROVED invoice can be marked paid (current status: {Status})."));
        }

        Status = Paid;
        return Result.Success();
    }
}
