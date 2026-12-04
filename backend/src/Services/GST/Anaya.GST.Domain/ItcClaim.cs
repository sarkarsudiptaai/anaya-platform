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
    public Result Reverse()
    {
        if (Status != Claimed)
        {
            return Result.Failure(Errors.Validation(
                "Only a CLAIMED ITC claim can be reversed."));
        }

        Status = Reversed;
        return Result.Success();
    }
}
