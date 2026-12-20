using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

// Slice 12 (S-E10.6–S-E10.9): GST ledger auto-posted from document tax
// snapshots (never caller-stated splits), GSTR-1/3B generated from the
// ledger with validation + JSON export + ARN tracking, ITC matched against
// imported GSTR-2B lines, registration masters with GSTIN validation, and
// e-invoice/e-way as a placeholder interface only (no vendor/portal named
// or invented; provider status NOT_CONFIGURED until Babi freezes one).

/// <summary>GSTIN format + checksum validation (15 chars: 2-digit state,
/// 10-char PAN, entity code, 'Z', check digit). Pure and testable.</summary>
public static class GstinValidator
{
    private const string Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    public static bool IsValid(string? gstin)
    {
        if (string.IsNullOrWhiteSpace(gstin)) return false;
        var g = gstin.Trim().ToUpperInvariant();
        if (g.Length != 15) return false;
        if (!char.IsDigit(g[0]) || !char.IsDigit(g[1])) return false;
        var state = int.Parse(g[..2]);
        if (state is < 1 or > 38) return false;
        // PAN: 5 letters, 4 digits, 1 letter.
        for (var i = 2; i < 7; i++) if (!char.IsLetter(g[i])) return false;
        for (var i = 7; i < 11; i++) if (!char.IsDigit(g[i])) return false;
        if (!char.IsLetter(g[11])) return false;
        if (g[13] != 'Z') return false;
        return CheckDigit(g[..14]) == g[14];
    }

    public static char CheckDigit(string first14)
    {
        var sum = 0;
        for (var i = 0; i < 14; i++)
        {
            var value = Chars.IndexOf(first14[i]);
            if (value < 0) return '?';
            var product = value * (i % 2 == 0 ? 1 : 2);
            sum += product / 36 + product % 36;
        }
        var check = (36 - sum % 36) % 36;
        return Chars[check];
    }

    public static string StateCodeOf(string gstin) =>
        gstin.Trim().ToUpperInvariant()[..2];
}

/// <summary>Per-state GST registration master. Scheme drives the tax engine
/// (composition charges no GST to customers and claims no ITC).</summary>
public sealed class GstRegistration : IAuditable
{
    public const string Regular = "REGULAR";
    public const string Composition = "COMPOSITION";
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Gstin { get; private set; } = string.Empty;
    public string StateCode { get; private set; } = string.Empty;
    public string LegalName { get; private set; } = string.Empty;
    public string Scheme { get; private set; } = Regular;
    public string Status { get; private set; } = Active;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public bool IsPrimary { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private GstRegistration() { }
    private GstRegistration(string gstin, string legalName, string scheme,
        DateOnly effectiveFrom, bool isPrimary)
    {
        Id = Guid.NewGuid(); Gstin = gstin; StateCode = GstinValidator.StateCodeOf(gstin);
        LegalName = legalName; Scheme = scheme; EffectiveFrom = effectiveFrom;
        IsPrimary = isPrimary;
    }

    public static Result<GstRegistration> Create(string gstin, string legalName,
        string scheme, DateOnly effectiveFrom, bool isPrimary)
    {
        if (!GstinValidator.IsValid(gstin))
            return Result<GstRegistration>.Failure(Errors.Validation(
                $"GSTIN '{gstin}' is not a valid GSTIN (format/checksum)."));
        if (string.IsNullOrWhiteSpace(legalName))
            return Result<GstRegistration>.Failure(Errors.Validation("LegalName is required."));
        if (scheme is not (Regular or Composition))
            return Result<GstRegistration>.Failure(Errors.Validation(
                "Scheme must be REGULAR or COMPOSITION."));
        if (effectiveFrom == default)
            return Result<GstRegistration>.Failure(Errors.Validation("EffectiveFrom is required."));
        return Result<GstRegistration>.Success(new GstRegistration(
            gstin.Trim().ToUpperInvariant(), legalName.Trim(), scheme, effectiveFrom, isPrimary));
    }

    public Result Deactivate(DateOnly effectiveTo)
    {
        if (Status != Active)
            return Result.Failure(Errors.Validation("Registration is already inactive."));
        Status = Inactive; EffectiveTo = effectiveTo;
        return Result.Success();
    }
}

/// <summary>HSN/rate line under a GST ledger entry (HSN summary source).</summary>
public sealed class GstLedgerLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid LedgerEntryId { get; private set; }
    public string? HsnCode { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal Qty { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private GstLedgerLine() { }
    public static GstLedgerLine Create(Guid ledgerEntryId, string? hsnCode, decimal taxRate,
        decimal qty, decimal taxableValue, decimal cgst, decimal sgst, decimal igst,
        decimal cess) => new()
    {
        Id = Guid.NewGuid(), LedgerEntryId = ledgerEntryId, HsnCode = hsnCode,
        TaxRate = taxRate, Qty = qty, TaxableValue = taxableValue, Cgst = cgst,
        Sgst = sgst, Igst = igst, Cess = cess,
    };
}

/// <summary>GST credit note issued against a return refund; tax reversal
/// computed in Returns from the stored snapshot, recorded here.</summary>
public sealed class GstCreditNote : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string CreditNoteNumber { get; private set; } = string.Empty;
    public Guid ReturnId { get; private set; }
    public Guid RefundId { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public string Period { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private GstCreditNote() { }
    public static GstCreditNote Create(string number, Guid returnId, Guid refundId,
        decimal taxable, decimal cgst, decimal sgst, decimal igst, decimal cess,
        string period) => new()
    {
        Id = Guid.NewGuid(), CreditNoteNumber = number, ReturnId = returnId,
        RefundId = refundId, TaxableValue = taxable, Cgst = cgst, Sgst = sgst,
        Igst = igst, Cess = cess, Period = period,
    };
}

/// <summary>One imported GSTR-2B line (import point only — the portal/vendor
/// is a placeholder; rows arrive by API/CSV from the CA/portal download).</summary>
public sealed class Gstr2bLine : IAuditable
{
    public const string Unmatched = "UNMATCHED";
    public const string Matched = "MATCHED";
    public const string Mismatch = "MISMATCH";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Period { get; private set; } = string.Empty;
    public string SupplierGstin { get; private set; } = string.Empty;
    public string InvoiceNumber { get; private set; } = string.Empty;
    public DateOnly InvoiceDate { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public decimal TotalTax => Cgst + Sgst + Igst + Cess;
    public string Status { get; private set; } = Unmatched;
    public Guid? MatchedItcClaimId { get; private set; }
    public string? ImportKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private Gstr2bLine() { }
    public static Result<Gstr2bLine> Create(string period, string supplierGstin,
        string invoiceNumber, DateOnly invoiceDate, decimal taxable, decimal cgst,
        decimal sgst, decimal igst, decimal cess, string? importKey)
    {
        if (!GstinValidator.IsValid(supplierGstin))
            return Result<Gstr2bLine>.Failure(Errors.Validation(
                $"Supplier GSTIN '{supplierGstin}' is invalid."));
        if (string.IsNullOrWhiteSpace(invoiceNumber) || string.IsNullOrWhiteSpace(period))
            return Result<Gstr2bLine>.Failure(Errors.Validation(
                "Period and InvoiceNumber are required."));
        if (taxable < 0 || cgst < 0 || sgst < 0 || igst < 0 || cess < 0)
            return Result<Gstr2bLine>.Failure(Errors.Validation("Amounts cannot be negative."));
        return Result<Gstr2bLine>.Success(new Gstr2bLine
        {
            Id = Guid.NewGuid(), Period = period.Trim(),
            SupplierGstin = supplierGstin.Trim().ToUpperInvariant(),
            InvoiceNumber = invoiceNumber.Trim(), InvoiceDate = invoiceDate,
            TaxableValue = taxable, Cgst = cgst, Sgst = sgst, Igst = igst,
            Cess = cess, ImportKey = importKey?.Trim(),
        });
    }

    public void MarkMatched(Guid itcClaimId)
    {
        Status = Matched; MatchedItcClaimId = itcClaimId;
    }

    public void MarkMismatch() => Status = Mismatch;
}

/// <summary>ITC mismatch case (worked in the ITC workbench; the Exceptions
/// service casing is the same fact published as ItcMismatchFound).</summary>
public sealed class ItcMismatchCase : IAuditable
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";
    public const string Accepted = "ACCEPTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? ItcClaimId { get; private set; }
    public Guid? Gstr2bLineId { get; private set; }
    public string SupplierGstin { get; private set; } = string.Empty;
    public string InvoiceNumber { get; private set; } = string.Empty;
    public decimal DifferenceAmount { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string Status { get; private set; } = Open;
    public Guid? ResolvedBy { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private ItcMismatchCase() { }
    public static ItcMismatchCase Create(Guid? itcClaimId, Guid? gstr2bLineId,
        string supplierGstin, string invoiceNumber, decimal difference, string reason) => new()
    {
        Id = Guid.NewGuid(), ItcClaimId = itcClaimId, Gstr2bLineId = gstr2bLineId,
        SupplierGstin = supplierGstin, InvoiceNumber = invoiceNumber,
        DifferenceAmount = difference, Reason = reason,
    };

    public Result Resolve(Guid actor, string? note, bool accept)
    {
        if (Status != Open)
            return Result.Failure(Errors.Validation($"Case is already {Status}."));
        Status = accept ? Accepted : Resolved;
        ResolvedBy = actor; ResolutionNote = note?.Trim();
        return Result.Success();
    }
}

/// <summary>ITC matching rule (explicit, pure): same supplier GSTIN + invoice
/// number (normalised), tax within ₹1 tolerance. Anything else is a case.</summary>
public static class ItcMatcher
{
    public const decimal Tolerance = 1m;

    public static string NormalizeInvoice(string number) =>
        new(number.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static bool Matches(string claimGstin, string claimInvoice, decimal claimTax,
        Gstr2bLine line) =>
        string.Equals(claimGstin.Trim(), line.SupplierGstin, StringComparison.OrdinalIgnoreCase)
        && NormalizeInvoice(claimInvoice) == NormalizeInvoice(line.InvoiceNumber)
        && Math.Abs(claimTax - line.TotalTax) <= Tolerance;
}

/// <summary>GSTR generation maths over ledger aggregates (pure).</summary>
public sealed record GstrSummary(decimal TaxableOutward, decimal CgstOut, decimal SgstOut,
    decimal IgstOut, decimal CessOut, decimal CreditNoteTaxable, decimal CreditNoteTax,
    decimal ItcClaimed, decimal ItcReversed)
{
    public decimal OutputTax => CgstOut + SgstOut + IgstOut + CessOut - CreditNoteTax;
    public decimal NetItc => ItcClaimed - ItcReversed;
    public decimal NetPayable => Math.Max(0m, OutputTax - NetItc);
    public decimal ItcCarriedForward => Math.Max(0m, NetItc - OutputTax);
}
