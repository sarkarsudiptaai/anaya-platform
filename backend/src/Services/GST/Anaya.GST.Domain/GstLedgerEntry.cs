using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One GST tax record per document: the CGST/SGST/IGST amounts on that
/// document and the ITC claimed against it, for one period. This ledger
/// is money-adjacent but NOT the Finance journal — it records tax amounts
/// per the DDL; it does not re-post Finance entries, and the Finance
/// journal never carries tax splits. Append-only: once recorded, an entry
/// is never edited or deleted (a correction is a new entry). Amounts are
/// never negative — the DDL has no CHECK on them, so the factory enforces
/// it (the JournalLine rule in Finance is stricter than its DDL the same
/// way).
/// </summary>
public sealed class GstLedgerEntry : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DocumentId { get; private set; }
    public string DocumentType { get; private set; } = string.Empty;
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal ItcClaimed { get; private set; }
    public string Period { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private GstLedgerEntry()
    {
    }

    private GstLedgerEntry(Guid documentId, string documentType, decimal cgst,
        decimal sgst, decimal igst, decimal itcClaimed, string period)
    {
        Id = Guid.NewGuid();
        DocumentId = documentId;
        DocumentType = documentType;
        Cgst = cgst;
        Sgst = sgst;
        Igst = igst;
        ItcClaimed = itcClaimed;
        Period = period;
    }

    public static Result<GstLedgerEntry> Create(Guid documentId, string documentType,
        decimal cgst, decimal sgst, decimal igst, decimal itcClaimed, string period)
    {
        if (documentId == Guid.Empty)
        {
            return Result<GstLedgerEntry>.Failure(Errors.Validation(
                "DocumentId is required."));
        }

        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<GstLedgerEntry>.Failure(Errors.Validation(
                "DocumentType is required."));
        }

        if (cgst < 0 || sgst < 0 || igst < 0 || itcClaimed < 0)
        {
            return Result<GstLedgerEntry>.Failure(Errors.Validation(
                "Tax amounts must not be negative."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<GstLedgerEntry>.Failure(Errors.Validation("Period is required."));
        }

        return Result<GstLedgerEntry>.Success(new GstLedgerEntry(documentId,
            documentType.Trim(), cgst, sgst, igst, itcClaimed, period.Trim()));
    }
}
