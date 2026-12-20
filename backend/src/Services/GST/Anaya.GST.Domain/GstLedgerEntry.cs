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
    // Slice 12 auto-posting snapshot fields.
    public const string Output = "OUTPUT";
    public const string Input = "INPUT";
    public const string CreditNoteDirection = "CREDIT_NOTE";
    public string Direction { get; private set; } = Output;
    public decimal TaxableValue { get; private set; }
    public decimal Cess { get; private set; }
    public string? DocumentNumber { get; private set; }
    public string? PlaceOfSupply { get; private set; }
    public string? CounterpartyGstin { get; private set; }
    public string? RegistrationGstin { get; private set; }
    public string Scheme { get; private set; } = "REGULAR";
    /// <summary>Idempotency key for auto-posted entries (source document).</summary>
    public string? SourceKey { get; private set; }
    public decimal TotalTax => Cgst + Sgst + Igst + Cess;
    public void SetSnapshot(string direction, decimal taxableValue, decimal cess,
        string? documentNumber, string? placeOfSupply, string? counterpartyGstin,
        string? registrationGstin, string scheme, string? sourceKey)
    {
        Direction = direction; TaxableValue = taxableValue; Cess = cess;
        DocumentNumber = documentNumber; PlaceOfSupply = placeOfSupply;
        CounterpartyGstin = counterpartyGstin; RegistrationGstin = registrationGstin;
        Scheme = scheme; SourceKey = sourceKey;
    }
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
