using System.Text.Json;
using Anaya.GST.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Books;

// Slice 12 GST books: registrations, ledger summary + HSN summary, GSTR-1/3B
// generation from the ledger (validation + JSON export + ARN), GSTR-2B
// import + ITC matching workbench, credit notes, and the e-invoice/e-way
// placeholder queue. Portal/vendor behaviour is NOT invented: the provider
// seam returns NOT_CONFIGURED until Babi freezes a vendor.

public sealed record RegistrationRequest(string Gstin, string LegalName, string Scheme,
    DateOnly EffectiveFrom, bool IsPrimary);
public sealed record RegistrationResponse(Guid Id, string Gstin, string StateCode,
    string LegalName, string Scheme, string Status, DateOnly EffectiveFrom, bool IsPrimary);

public sealed record GstSummaryResponse(string Period, decimal TaxableOutward,
    decimal CgstOut, decimal SgstOut, decimal IgstOut, decimal CessOut,
    decimal CreditNoteTaxable, decimal CreditNoteTax, decimal OutputTax,
    decimal ItcClaimed, decimal ItcReversed, decimal NetItc, decimal NetPayable,
    decimal ItcCarriedForward, int LedgerEntries, int OpenMismatchCases);

public sealed record HsnSummaryRow(string HsnCode, decimal TaxRate, decimal Qty,
    decimal TaxableValue, decimal Cgst, decimal Sgst, decimal Igst, decimal Cess);

public sealed record GenerateReturnRequest(string ReturnType, string Period,
    string? RegistrationGstin);
public sealed record FilingResponse(Guid Id, string ReturnType, string Period, string Status,
    DateTimeOffset? FiledAt, string? Arn, DateTimeOffset? GeneratedAt,
    string? RegistrationGstin, JsonElement? Summary, IReadOnlyList<string> ValidationErrors);

public sealed record Gstr2bImportRow(string SupplierGstin, string InvoiceNumber,
    DateOnly InvoiceDate, decimal TaxableValue, decimal Cgst, decimal Sgst,
    decimal Igst, decimal Cess, string? ImportKey);
public sealed record Gstr2bImportRequest(string Period, IReadOnlyList<Gstr2bImportRow> Rows);
public sealed record Gstr2bImportResult(int Received, int Imported, int Duplicates,
    int Rejected, IReadOnlyList<string> Errors);
public sealed record ItcMatchResult(int Matched, int MismatchCases, int UnmatchedClaims,
    int Unmatched2bLines);
public sealed record MismatchCaseResponse(Guid Id, Guid? ItcClaimId, string SupplierGstin,
    string InvoiceNumber, decimal DifferenceAmount, string Reason, string Status);
public sealed record ResolveCaseRequest(string? Note, bool Accept);
public sealed record ItcClaimDetailResponse(Guid Id, Guid SupplierInvoiceId, decimal ItcAmount,
    string Status, string? SupplierGstin, string? InvoiceNumber, DateOnly? InvoiceDate,
    string Eligibility, string? ReversalReason, string Period, DateOnly? ReversalDueOn);
public sealed record ReverseItcRequest(string Reason);
public sealed record EligibilityRequest(string Eligibility, string? Reason);

public sealed record EDocumentRequest(Guid DocumentId, string DocumentType, string? PayloadJson);
public sealed record EDocumentResponse(Guid Id, Guid DocumentId, string Status,
    string ProviderStatus, int RetryCount, DateTimeOffset? CancelDeadline,
    string? ProviderError, string? Reference);

/// <summary>E-invoice/e-way provider seam. The only implementation today is
/// NOT_CONFIGURED: it queues the document with its payload and reports that
/// no provider is frozen. No portal behaviour is invented.</summary>
public interface IEInvoiceProvider
{
    string Status { get; }
    Task<(bool Ok, string? Reference, string? Error)> SubmitAsync(string payloadJson,
        CancellationToken ct);
}

public sealed class NotConfiguredEInvoiceProvider : IEInvoiceProvider
{
    public string Status => EInvoice.ProviderNotConfigured;
    public Task<(bool, string?, string?)> SubmitAsync(string payloadJson, CancellationToken ct) =>
        Task.FromResult<(bool, string?, string?)>((false, null,
            "No e-invoice/e-way provider is configured (vendor freeze pending); " +
            "document queued with payload only."));
}

public sealed class GstBooksService
{
    private readonly IGstDbContext _db;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IEInvoiceProvider _provider;

    public GstBooksService(IGstDbContext db, IOutboxWriter outbox,
        ITenantProvider tenant, IEInvoiceProvider provider)
    {
        _db = db; _outbox = outbox; _tenant = tenant; _provider = provider;
    }

    public static string PeriodOf(DateTimeOffset at) =>
        $"{at.UtcDateTime.Year:D4}-{at.UtcDateTime.Month:D2}";

    public async Task<GstRegistration?> PrimaryRegistrationAsync(CancellationToken ct) =>
        await _db.GstRegistrations
            .Where(r => r.Status == GstRegistration.Active)
            .OrderByDescending(r => r.IsPrimary).FirstOrDefaultAsync(ct);

    // ---- Registrations ----
    public async Task<Result<RegistrationResponse>> CreateRegistrationAsync(
        RegistrationRequest request, CancellationToken ct)
    {
        if (await _db.GstRegistrations.AnyAsync(
                r => r.Gstin == request.Gstin.Trim().ToUpperInvariant(), ct))
            return Result<RegistrationResponse>.Failure(Errors.Conflict(
                $"GSTIN {request.Gstin} is already registered."));
        var created = GstRegistration.Create(request.Gstin, request.LegalName,
            request.Scheme, request.EffectiveFrom, request.IsPrimary);
        if (created.IsFailure) return Result<RegistrationResponse>.Failure(created.Error!);
        var reg = created.Value!;
        _db.GstRegistrations.Add(reg);
        await _outbox.AddAsync("GstRegistration", reg.Id, nameof(GstRegistrationCreated),
            new GstRegistrationCreated(_tenant.TenantId, reg.Id, reg.Gstin, reg.StateCode,
                reg.Scheme, DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<RegistrationResponse>.Success(ToResponse(reg));
    }

    public async Task<IReadOnlyList<RegistrationResponse>> ListRegistrationsAsync(
        CancellationToken ct) =>
        (await _db.GstRegistrations.OrderBy(r => r.StateCode).ToListAsync(ct))
            .Select(ToResponse).ToList();

    private static RegistrationResponse ToResponse(GstRegistration r) => new(r.Id, r.Gstin,
        r.StateCode, r.LegalName, r.Scheme, r.Status, r.EffectiveFrom, r.IsPrimary);

    // ---- Summary / HSN ----
    public async Task<GstrSummary> ComputeSummaryAsync(string period, CancellationToken ct)
    {
        var entries = await _db.GstLedgerEntries.Where(e => e.Period == period).ToListAsync(ct);
        var output = entries.Where(e => e.Direction == GstLedgerEntry.Output).ToList();
        var creditNotes = entries.Where(e => e.Direction == GstLedgerEntry.CreditNoteDirection).ToList();
        var claims = await _db.ItcClaims.Where(c => c.Period == period).ToListAsync(ct);
        return new GstrSummary(
            output.Sum(e => e.TaxableValue), output.Sum(e => e.Cgst),
            output.Sum(e => e.Sgst), output.Sum(e => e.Igst), output.Sum(e => e.Cess),
            creditNotes.Sum(e => e.TaxableValue),
            creditNotes.Sum(e => e.Cgst + e.Sgst + e.Igst + e.Cess),
            claims.Where(c => c.Status == ItcClaim.Claimed
                && c.Eligibility == ItcClaim.Eligible).Sum(c => c.ItcAmount),
            claims.Where(c => c.Status == ItcClaim.Reversed).Sum(c => c.ItcAmount));
    }

    public async Task<GstSummaryResponse> SummaryAsync(string period, CancellationToken ct)
    {
        var s = await ComputeSummaryAsync(period, ct);
        return new GstSummaryResponse(period, s.TaxableOutward, s.CgstOut, s.SgstOut,
            s.IgstOut, s.CessOut, s.CreditNoteTaxable, s.CreditNoteTax, s.OutputTax,
            s.ItcClaimed, s.ItcReversed, s.NetItc, s.NetPayable, s.ItcCarriedForward,
            await _db.GstLedgerEntries.CountAsync(e => e.Period == period, ct),
            await _db.ItcMismatchCases.CountAsync(c => c.Status == ItcMismatchCase.Open, ct));
    }

    public async Task<IReadOnlyList<HsnSummaryRow>> HsnSummaryAsync(string period,
        CancellationToken ct)
    {
        var entryIds = await _db.GstLedgerEntries
            .Where(e => e.Period == period && e.Direction == GstLedgerEntry.Output)
            .Select(e => e.Id).ToListAsync(ct);
        var lines = await _db.GstLedgerLines
            .Where(l => entryIds.Contains(l.LedgerEntryId)).ToListAsync(ct);
        return lines.GroupBy(l => (Hsn: l.HsnCode ?? "UNKNOWN", l.TaxRate))
            .Select(g => new HsnSummaryRow(g.Key.Hsn, g.Key.TaxRate, g.Sum(l => l.Qty),
                g.Sum(l => l.TaxableValue), g.Sum(l => l.Cgst), g.Sum(l => l.Sgst),
                g.Sum(l => l.Igst), g.Sum(l => l.Cess)))
            .OrderBy(r => r.HsnCode).ThenBy(r => r.TaxRate).ToList();
    }

    /// <summary>Invoice register (S-E10.13): output ledger for the period.</summary>
    public async Task<IReadOnlyList<object>> InvoiceRegisterAsync(string period,
        CancellationToken ct)
    {
        var entries = await _db.GstLedgerEntries
            .Where(e => e.Period == period && e.Direction == GstLedgerEntry.Output)
            .OrderBy(e => e.CreatedAt).ToListAsync(ct);
        return entries.Select(e => (object)new
        {
            e.Id, e.DocumentType, e.DocumentId, e.DocumentNumber, e.TaxableValue,
            e.Cgst, e.Sgst, e.Igst, e.Cess, e.PlaceOfSupply, e.CounterpartyGstin,
            e.Scheme, e.Period,
        }).ToList();
    }

    // ---- GSTR generation / filing ----
    public async Task<Result<FilingResponse>> GenerateReturnAsync(
        GenerateReturnRequest request, CancellationToken ct)
    {
        if (request.ReturnType is not (GstFiling.Gstr1 or GstFiling.Gstr3B))
            return Result<FilingResponse>.Failure(Errors.Validation(
                "ReturnType must be GSTR1 or GSTR3B."));
        var filing = await _db.GstFilings.FirstOrDefaultAsync(f =>
            f.ReturnType == request.ReturnType && f.Period == request.Period, ct);
        if (filing is { Status: GstFiling.Filed })
            return Result<FilingResponse>.Failure(Errors.Validation(
                "A FILED return is immutable; it cannot be regenerated."));
        if (filing is null)
        {
            filing = GstFiling.Create(request.ReturnType, request.Period).Value!;
            _db.GstFilings.Add(filing);
        }

        var summary = await ComputeSummaryAsync(request.Period, ct);
        var hsn = await HsnSummaryAsync(request.Period, ct);
        var errors = new List<string>();
        var registration = request.RegistrationGstin is null
            ? await PrimaryRegistrationAsync(ct)
            : await _db.GstRegistrations.FirstOrDefaultAsync(
                r => r.Gstin == request.RegistrationGstin, ct);
        if (registration is null)
            errors.Add("No GST registration master for this return; add one before filing.");
        else if (registration.Scheme == GstRegistration.Composition
                 && summary.ItcClaimed > 0)
            errors.Add("Composition scheme cannot claim ITC; reverse the claims.");
        var unknownHsn = hsn.Where(h => h.HsnCode == "UNKNOWN").Sum(h => h.TaxableValue);
        if (unknownHsn > 0)
            errors.Add($"HSN missing on outward lines totalling {unknownHsn}; " +
                       "HSN summary will be incomplete.");
        var openCases = await _db.ItcMismatchCases
            .CountAsync(c => c.Status == ItcMismatchCase.Open, ct);
        if (openCases > 0)
            errors.Add($"{openCases} open ITC mismatch case(s); ITC may change on resolution.");
        var entries = await _db.GstLedgerEntries
            .Where(e => e.Period == request.Period).ToListAsync(ct);
        if (entries.Any(e => e.Cgst > 0 && e.Igst > 0))
            errors.Add("Ledger has entries with both CGST and IGST; check place of supply.");

        var payload = new
        {
            returnType = request.ReturnType,
            period = request.Period,
            registrationGstin = registration?.Gstin,
            scheme = registration?.Scheme,
            outward = new
            {
                taxable = summary.TaxableOutward, cgst = summary.CgstOut,
                sgst = summary.SgstOut, igst = summary.IgstOut, cess = summary.CessOut,
            },
            creditNotes = new
            {
                taxable = summary.CreditNoteTaxable, tax = summary.CreditNoteTax,
            },
            hsnSummary = hsn,
            itc = new
            {
                claimed = summary.ItcClaimed, reversed = summary.ItcReversed,
                net = summary.NetItc,
            },
            outputTax = summary.OutputTax,
            netPayable = summary.NetPayable,
            itcCarriedForward = summary.ItcCarriedForward,
            documentCount = entries.Count,
        };
        filing.SetGenerated(JsonSerializer.Serialize(payload),
            JsonSerializer.Serialize(errors), registration?.Gstin);
        await _outbox.AddAsync("GstFiling", filing.Id, nameof(GstReturnGenerated),
            new GstReturnGenerated(_tenant.TenantId, filing.Id, filing.ReturnType,
                filing.Period, summary.OutputTax, summary.NetItc, summary.NetPayable,
                DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<FilingResponse>.Success(ToResponse(filing));
    }

    public async Task<Result<FilingResponse>> FileReturnAsync(Guid id, string? arn,
        CancellationToken ct)
    {
        var filing = await _db.GstFilings.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (filing is null)
            return Result<FilingResponse>.Failure(Errors.NotFound("Filing was not found."));
        if (filing.GeneratedAt is null)
            return Result<FilingResponse>.Failure(Errors.Validation(
                "Generate the return from the ledger before filing it."));
        var filed = filing.File();
        if (filed.IsFailure) return Result<FilingResponse>.Failure(filed.Error!);
        if (!string.IsNullOrWhiteSpace(arn))
        {
            var set = filing.SetArn(arn);
            if (set.IsFailure) return Result<FilingResponse>.Failure(set.Error!);
        }
        await _outbox.AddAsync("GstFiling", filing.Id, nameof(GstFilingSubmitted),
            new GstFilingSubmitted(_tenant.TenantId, filing.Id, filing.ReturnType,
                filing.Period, filing.FiledAt!.Value, DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<FilingResponse>.Success(ToResponse(filing));
    }

    public async Task<IReadOnlyList<FilingResponse>> ListFilingsAsync(CancellationToken ct) =>
        (await _db.GstFilings.OrderByDescending(f => f.Period).ToListAsync(ct))
            .Select(ToResponse).ToList();

    private static FilingResponse ToResponse(GstFiling f) => new(f.Id, f.ReturnType,
        f.Period, f.Status, f.FiledAt, f.Arn, f.GeneratedAt, f.RegistrationGstin,
        f.SummaryJson is null ? null : JsonDocument.Parse(f.SummaryJson).RootElement,
        f.ValidationErrorsJson is null
            ? Array.Empty<string>()
            : JsonSerializer.Deserialize<List<string>>(f.ValidationErrorsJson)
              ?? new List<string>());

    // ---- GSTR-2B import + ITC matching ----
    public async Task<Gstr2bImportResult> Import2bAsync(Gstr2bImportRequest request,
        CancellationToken ct)
    {
        var imported = 0; var duplicates = 0; var errors = new List<string>();
        foreach (var row in request.Rows)
        {
            var key = row.ImportKey
                ?? $"{request.Period}:{row.SupplierGstin}:{row.InvoiceNumber}";
            if (await _db.Gstr2bLines.AnyAsync(l => l.ImportKey == key, ct))
            {
                duplicates++;
                continue;
            }
            var created = Gstr2bLine.Create(request.Period, row.SupplierGstin,
                row.InvoiceNumber, row.InvoiceDate, row.TaxableValue, row.Cgst,
                row.Sgst, row.Igst, row.Cess, key);
            if (created.IsFailure)
            {
                errors.Add($"{row.InvoiceNumber}: {created.Error!.Message}");
                continue;
            }
            _db.Gstr2bLines.Add(created.Value!);
            imported++;
        }
        await _db.SaveChangesAsync(ct);
        return new Gstr2bImportResult(request.Rows.Count, imported, duplicates,
            errors.Count, errors);
    }

    /// <summary>Matches CLAIMED ITC against 2B lines for the period; every
    /// break becomes a mismatch case (published for Exceptions) — nothing is
    /// silently written off.</summary>
    public async Task<ItcMatchResult> MatchItcAsync(string period, CancellationToken ct)
    {
        var claims = await _db.ItcClaims
            .Where(c => c.Period == period && c.Status == ItcClaim.Claimed).ToListAsync(ct);
        var lines = await _db.Gstr2bLines.Where(l => l.Period == period).ToListAsync(ct);
        var matched = 0; var cases = 0;
        foreach (var claim in claims)
        {
            if (claim.SupplierGstin is null || claim.InvoiceNumber is null)
            {
                cases += await CaseMismatchAsync(claim.Id, null, claim.SupplierGstin ?? "",
                    claim.InvoiceNumber ?? "", claim.ItcAmount,
                    "ITC claim has no supplier GSTIN/invoice number to match against 2B.", ct);
                continue;
            }
            var candidates = lines.Where(l =>
                string.Equals(l.SupplierGstin, claim.SupplierGstin,
                    StringComparison.OrdinalIgnoreCase)
                && ItcMatcher.NormalizeInvoice(l.InvoiceNumber)
                    == ItcMatcher.NormalizeInvoice(claim.InvoiceNumber)).ToList();
            var exact = candidates.FirstOrDefault(l =>
                ItcMatcher.Matches(claim.SupplierGstin, claim.InvoiceNumber,
                    claim.ItcAmount, l));
            if (exact is not null)
            {
                exact.MarkMatched(claim.Id);
                matched++;
            }
            else if (candidates.Count > 0)
            {
                var line = candidates[0];
                line.MarkMismatch();
                cases += await CaseMismatchAsync(claim.Id, line.Id, claim.SupplierGstin,
                    claim.InvoiceNumber, claim.ItcAmount - line.TotalTax,
                    $"2B tax {line.TotalTax} differs from claimed {claim.ItcAmount}.", ct);
            }
            else
            {
                cases += await CaseMismatchAsync(claim.Id, null, claim.SupplierGstin,
                    claim.InvoiceNumber, claim.ItcAmount,
                    "Invoice not present in GSTR-2B for the period.", ct);
            }
        }
        var unmatched2b = lines.Count(l => l.Status == Gstr2bLine.Unmatched);
        foreach (var line in lines.Where(l => l.Status == Gstr2bLine.Unmatched))
        {
            cases += await CaseMismatchAsync(null, line.Id, line.SupplierGstin,
                line.InvoiceNumber, line.TotalTax,
                "2B line has no ITC claim (credit available but not claimed, or unknown invoice).",
                ct);
        }
        await _db.SaveChangesAsync(ct);
        return new ItcMatchResult(matched, cases,
            claims.Count - matched, unmatched2b);
    }

    private async Task<int> CaseMismatchAsync(Guid? claimId, Guid? lineId, string gstin,
        string invoice, decimal difference, string reason, CancellationToken ct)
    {
        var exists = await _db.ItcMismatchCases.AnyAsync(c =>
            c.Status == ItcMismatchCase.Open && c.ItcClaimId == claimId
            && c.Gstr2bLineId == lineId && c.Reason == reason, ct);
        if (exists) return 0;
        var mismatch = ItcMismatchCase.Create(claimId, lineId, gstin, invoice,
            difference, reason);
        _db.ItcMismatchCases.Add(mismatch);
        await _outbox.AddAsync("ItcMismatchCase", mismatch.Id, nameof(ItcMismatchFound),
            new ItcMismatchFound(_tenant.TenantId, mismatch.Id, claimId, gstin, invoice,
                difference, reason, DateTimeOffset.UtcNow), ct);
        return 1;
    }

    public async Task<IReadOnlyList<MismatchCaseResponse>> ListMismatchCasesAsync(
        string? status, CancellationToken ct) =>
        (await _db.ItcMismatchCases.Where(c => status == null || c.Status == status)
            .OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct))
            .Select(c => new MismatchCaseResponse(c.Id, c.ItcClaimId, c.SupplierGstin,
                c.InvoiceNumber, c.DifferenceAmount, c.Reason, c.Status)).ToList();

    public async Task<Result> ResolveMismatchCaseAsync(Guid id, ResolveCaseRequest request,
        Guid actor, CancellationToken ct)
    {
        var mismatch = await _db.ItcMismatchCases.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (mismatch is null)
            return Result.Failure(Errors.NotFound("Mismatch case was not found."));
        var result = mismatch.Resolve(actor, request.Note, request.Accept);
        if (result.IsFailure) return result;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<ItcClaimDetailResponse>> ListItcClaimsAsync(
        string? period, CancellationToken ct) =>
        (await _db.ItcClaims.Where(c => period == null || c.Period == period)
            .OrderByDescending(c => c.CreatedAt).Take(300).ToListAsync(ct))
            .Select(ToResponse).ToList();

    /// <summary>Claims past the 180-day supplier-payment deadline, still claimed.</summary>
    public async Task<IReadOnlyList<ItcClaimDetailResponse>> ItcReversalDueAsync(
        DateOnly asOf, CancellationToken ct)
    {
        var claims = await _db.ItcClaims
            .Where(c => c.Status == ItcClaim.Claimed && c.InvoiceDate != null)
            .ToListAsync(ct);
        return claims.Where(c => c.ReversalDueOn.HasValue && c.ReversalDueOn.Value < asOf)
            .Select(ToResponse).ToList();
    }

    public async Task<Result<ItcClaimDetailResponse>> ReverseItcAsync(Guid id,
        ReverseItcRequest request, CancellationToken ct)
    {
        var claim = await _db.ItcClaims.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (claim is null)
            return Result<ItcClaimDetailResponse>.Failure(Errors.NotFound("ITC claim was not found."));
        var reversed = claim.Reverse(request.Reason);
        if (reversed.IsFailure) return Result<ItcClaimDetailResponse>.Failure(reversed.Error!);
        await _outbox.AddAsync("ItcClaim", claim.Id, nameof(ItcClaimReversed),
            new ItcClaimReversed(_tenant.TenantId, claim.Id, claim.SupplierInvoiceId,
                claim.ItcAmount, DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<ItcClaimDetailResponse>.Success(ToResponse(claim));
    }

    public async Task<Result<ItcClaimDetailResponse>> SetEligibilityAsync(Guid id,
        EligibilityRequest request, CancellationToken ct)
    {
        var claim = await _db.ItcClaims.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (claim is null)
            return Result<ItcClaimDetailResponse>.Failure(Errors.NotFound("ITC claim was not found."));
        var set = claim.SetEligibility(request.Eligibility, request.Reason);
        if (set.IsFailure) return Result<ItcClaimDetailResponse>.Failure(set.Error!);
        // Blocked/ineligible credit reverses immediately, with audit reason.
        if (request.Eligibility != ItcClaim.Eligible && claim.Status == ItcClaim.Claimed)
        {
            claim.Reverse(request.Reason ?? $"ITC marked {request.Eligibility}.");
            await _outbox.AddAsync("ItcClaim", claim.Id, nameof(ItcClaimReversed),
                new ItcClaimReversed(_tenant.TenantId, claim.Id, claim.SupplierInvoiceId,
                    claim.ItcAmount, DateTimeOffset.UtcNow), ct);
        }
        await _db.SaveChangesAsync(ct);
        return Result<ItcClaimDetailResponse>.Success(ToResponse(claim));
    }

    private static ItcClaimDetailResponse ToResponse(ItcClaim c) => new(c.Id,
        c.SupplierInvoiceId, c.ItcAmount, c.Status, c.SupplierGstin, c.InvoiceNumber,
        c.InvoiceDate, c.Eligibility, c.ReversalReason, c.Period, c.ReversalDueOn);

    // ---- E-invoice / e-way placeholder queue ----
    public async Task<Result<EDocumentResponse>> RequestEInvoiceAsync(
        EDocumentRequest request, CancellationToken ct)
    {
        var existing = await _db.EInvoices.FirstOrDefaultAsync(
            e => e.InvoiceId == request.DocumentId && e.Status != EInvoice.Cancelled, ct);
        if (existing is not null)
            return Result<EDocumentResponse>.Success(ToResponse(existing));
        var created = EInvoice.Create(request.DocumentId, null, null, null);
        if (created.IsFailure) return Result<EDocumentResponse>.Failure(created.Error!);
        var doc = created.Value!;
        var (ok, reference, error) = await _provider.SubmitAsync(
            request.PayloadJson ?? "{}", ct);
        doc.SetProvider(ok ? EInvoice.ProviderIssued : _provider.Status,
            request.PayloadJson, error, DateTimeOffset.UtcNow.AddHours(24));
        _db.EInvoices.Add(doc);
        await _db.SaveChangesAsync(ct);
        return Result<EDocumentResponse>.Success(ToResponse(doc));
    }

    public async Task<Result<EDocumentResponse>> RetryEInvoiceAsync(Guid id,
        CancellationToken ct)
    {
        var doc = await _db.EInvoices.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (doc is null)
            return Result<EDocumentResponse>.Failure(Errors.NotFound("E-invoice was not found."));
        if (doc.Status == EInvoice.Cancelled)
            return Result<EDocumentResponse>.Failure(Errors.Validation(
                "A cancelled e-invoice cannot be retried."));
        doc.RecordRetry();
        var (ok, _, error) = await _provider.SubmitAsync(doc.PayloadJson ?? "{}", ct);
        doc.SetProvider(ok ? EInvoice.ProviderIssued : _provider.Status,
            doc.PayloadJson, error, doc.CancelDeadline);
        await _db.SaveChangesAsync(ct);
        return Result<EDocumentResponse>.Success(ToResponse(doc));
    }

    public async Task<Result<EDocumentResponse>> CancelEInvoiceAsync(Guid id,
        CancellationToken ct)
    {
        var doc = await _db.EInvoices.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (doc is null)
            return Result<EDocumentResponse>.Failure(Errors.NotFound("E-invoice was not found."));
        if (doc.CancelDeadline.HasValue && DateTimeOffset.UtcNow > doc.CancelDeadline.Value
            && doc.ProviderStatus == EInvoice.ProviderIssued)
            return Result<EDocumentResponse>.Failure(Errors.Validation(
                "Cancel window has passed for this e-invoice."));
        var cancelled = doc.Cancel();
        if (cancelled.IsFailure) return Result<EDocumentResponse>.Failure(cancelled.Error!);
        await _outbox.AddAsync("EInvoice", doc.Id, nameof(EInvoiceCancelled),
            new EInvoiceCancelled(_tenant.TenantId, doc.Id, doc.InvoiceId,
                DateTimeOffset.UtcNow), ct);
        await _db.SaveChangesAsync(ct);
        return Result<EDocumentResponse>.Success(ToResponse(doc));
    }

    public async Task<Result<EDocumentResponse>> RequestEWayBillAsync(
        EDocumentRequest request, CancellationToken ct)
    {
        var created = EWayBill.Create(request.DocumentType, request.DocumentId, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        if (created.IsFailure) return Result<EDocumentResponse>.Failure(created.Error!);
        var doc = created.Value!;
        var (ok, _, error) = await _provider.SubmitAsync(request.PayloadJson ?? "{}", ct);
        doc.SetProvider(ok ? EWayBill.ProviderIssued : _provider.Status,
            request.PayloadJson, error, DateTimeOffset.UtcNow.AddHours(24));
        _db.EWayBills.Add(doc);
        await _db.SaveChangesAsync(ct);
        return Result<EDocumentResponse>.Success(ToResponse(doc));
    }

    public async Task<IReadOnlyList<EDocumentResponse>> ListEInvoicesAsync(
        CancellationToken ct) =>
        (await _db.EInvoices.OrderByDescending(e => e.CreatedAt).Take(200).ToListAsync(ct))
            .Select(ToResponse).ToList();

    public async Task<IReadOnlyList<EDocumentResponse>> ListEWayBillsAsync(
        CancellationToken ct) =>
        (await _db.EWayBills.OrderByDescending(e => e.CreatedAt).Take(200).ToListAsync(ct))
            .Select(ToResponse).ToList();

    private static EDocumentResponse ToResponse(EInvoice e) => new(e.Id, e.InvoiceId,
        e.Status, e.ProviderStatus, e.RetryCount, e.CancelDeadline, e.ProviderError, e.Irn);
    private static EDocumentResponse ToResponse(EWayBill e) => new(e.Id, e.DocumentId,
        e.Status, e.ProviderStatus, e.RetryCount, e.CancelDeadline, e.ProviderError,
        e.EwbNumber);
}
