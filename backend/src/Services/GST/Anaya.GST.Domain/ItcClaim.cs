using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One input tax credit claim against a supplier invoice (the invoice
/// lives in Procurement — plain uuid, no FK across services). A claim is
/// a positive amount. Reversal is the only transition: a reversed claim
/// frees its amount for a fresh claim. There is no APPROVED state in the
/// DDL — approval is not part of this service's lifecycle, so none is
/// invented. Whether a claim may be made at all is enforced in the
/// handler, not here: the cumulative CLAIMED amount for the invoice must
/// not exceed what the GST ledger states for that document.
/// </summary>
public sealed class ItcClaim : IAuditable
{
    public const string Claimed = "CLAIMED";
    public const string Reversed = "REVERSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SupplierInvoiceId { get; private set; }
    public decimal ItcAmount { get; private set; }
    public string Status { get; private set; } = Claimed;
    // Slice 12 matching/eligibility fields.
    public const string Eligible = "ELIGIBLE";
    public const string Blocked = "BLOCKED";
    public const string Ineligible = "INELIGIBLE";
    public string? SupplierGstin { get; private set; }
    public string? InvoiceNumber { get; private set; }
    public DateOnly? InvoiceDate { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public string Eligibility { get; private set; } = Eligible;
    public string? ReversalReason { get; private set; }
    public string Period { get; private set; } = string.Empty;
    /// <summary>180-day payment rule: ITC reverses if the supplier is not
    /// paid within 180 days of the invoice date.</summary>
    public DateOnly? ReversalDueOn => InvoiceDate?.AddDays(180);
    public void SetDetails(string? supplierGstin, string? invoiceNumber,
        DateOnly? invoiceDate, decimal cgst, decimal sgst, decimal igst, string period)
    {
        SupplierGstin = supplierGstin; InvoiceNumber = invoiceNumber;
        InvoiceDate = invoiceDate; Cgst = cgst; Sgst = sgst; Igst = igst;
        Period = period;
    }
    public Result SetEligibility(string eligibility, string? reason)
    {
        if (eligibility is not (Eligible or Blocked or Ineligible))
            return Result.Failure(Errors.Validation(
                "Eligibility must be ELIGIBLE, BLOCKED or INELIGIBLE."));
        Eligibility = eligibility;
        if (eligibility != Eligible) ReversalReason = reason?.Trim();
        return Result.Success();
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ItcClaim()
    {
    }

    private ItcClaim(Guid supplierInvoiceId, decimal itcAmount)
    {
        Id = Guid.NewGuid();
        SupplierInvoiceId = supplierInvoiceId;
        ItcAmount = itcAmount;
    }

    public static Result<ItcClaim> Create(Guid supplierInvoiceId, decimal itcAmount)
    {
        if (supplierInvoiceId == Guid.Empty)
        {
            return Result<ItcClaim>.Failure(Errors.Validation(
                "SupplierInvoiceId is required."));
        }

        if (itcAmount <= 0)
        {
            return Result<ItcClaim>.Failure(Errors.Validation(
                "ItcAmount must be greater than zero."));
        }

        return Result<ItcClaim>.Success(new ItcClaim(supplierInvoiceId, itcAmount));
    }

    /// <summary>Reverses a claim, freeing its amount for a fresh claim.</summary>
    public Result Reverse() => Reverse(null);

    public Result Reverse(string? reason)
    {
        if (Status != Claimed)
        {
            return Result.Failure(Errors.Validation(
                "Only a CLAIMED ITC claim can be reversed."));
        }

        Status = Reversed;
        if (!string.IsNullOrWhiteSpace(reason)) ReversalReason = reason.Trim();
        return Result.Success();
    }
}
