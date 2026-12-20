using Anaya.GST.Application.Books;
using Anaya.GST.Application.Repositories;
using Anaya.GST.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Consumers;

// Slice 12 (S-E10.6/10/11): GST ledger auto-posting from document tax
// snapshots. Inbox-idempotent + SourceKey unique. No caller-stated split is
// accepted here either: amounts come from the POS/Orders/Returns/Procurement
// snapshot on the event; a missing snapshot cases a mismatch, never a guess.

public sealed class GstConsumers
{
    private readonly IInboxStore _inbox;
    private readonly IGstDbContext _db;
    private readonly GstBooksService _books;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public GstConsumers(IInboxStore inbox, IGstDbContext db, GstBooksService books,
        IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox; _db = db; _books = books; _uow = uow; _outbox = outbox;
    }

    private async Task<GstLedgerEntry?> AddLedgerAsync(Guid tenantId, Guid documentId,
        string documentType, string direction, decimal taxable, decimal cgst,
        decimal sgst, decimal igst, decimal cess, decimal itcClaimed, string period,
        string? documentNumber, string? placeOfSupply, string? counterpartyGstin,
        string sourceKey, CancellationToken ct)
    {
        if (await _db.GstLedgerEntries.AnyAsync(e => e.SourceKey == sourceKey, ct))
            return null;
        var registration = await _books.PrimaryRegistrationAsync(ct);
        var created = GstLedgerEntry.Create(documentId, documentType, cgst, sgst, igst,
            itcClaimed, period);
        if (created.IsFailure) return null;
        var entry = created.Value!;
        entry.TenantId = tenantId;
        entry.SetSnapshot(direction, taxable, cess, documentNumber, placeOfSupply,
            counterpartyGstin, registration?.Gstin,
            registration?.Scheme ?? GstRegistration.Regular, sourceKey);
        _db.GstLedgerEntries.Add(entry);
        await _outbox.AddAsync("GstLedgerEntry", entry.Id, nameof(GstLedgerEntryRecorded),
            new GstLedgerEntryRecorded(tenantId, entry.Id, documentType, documentId,
                cgst, sgst, igst, itcClaimed, period, DateTimeOffset.UtcNow), ct);
        return entry;
    }

    public async Task<Result> HandleAsync(PosSaleCompleted evt, CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync($"PosSaleCompleted:{evt.SaleId}", evt.TenantId, ct))
            return Result.Success();
        var period = GstBooksService.PeriodOf(evt.OccurredAt);
        var cgst = evt.CgstAmount ?? evt.Lines.Sum(l => l.CgstAmount ?? 0m);
        var sgst = evt.SgstAmount ?? evt.Lines.Sum(l => l.SgstAmount ?? 0m);
        var igst = evt.IgstAmount ?? evt.Lines.Sum(l => l.IgstAmount ?? 0m);
        var cess = evt.CessAmount ?? evt.Lines.Sum(l => l.CessAmount ?? 0m);
        var taxable = evt.TaxableTotal ?? evt.Lines.Sum(l => l.TaxableValue ?? 0m);
        if (taxable == 0m && evt.TaxTotal is > 0)
            taxable = evt.GrandTotal - evt.TaxTotal.Value;
        var entry = await AddLedgerAsync(evt.TenantId, evt.SaleId, "POS_SALE",
            GstLedgerEntry.Output, taxable, cgst, sgst, igst, cess, 0m, period,
            evt.InvoiceNumber, evt.PlaceOfSupply, null, $"POS_SALE:{evt.SaleId}", ct);
        if (entry is not null)
        {
            foreach (var line in evt.Lines)
            {
                var ledgerLine = GstLedgerLine.Create(entry.Id, line.HsnCode,
                    line.TaxRate ?? 0m, line.Qty, line.TaxableValue ?? 0m,
                    line.CgstAmount ?? 0m, line.SgstAmount ?? 0m,
                    line.IgstAmount ?? 0m, line.CessAmount ?? 0m);
                ledgerLine.TenantId = evt.TenantId;
                _db.GstLedgerLines.Add(ledgerLine);
            }
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(OrderInvoiceIssued evt, CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync($"OrderInvoiceIssued:{evt.InvoiceId}", evt.TenantId, ct))
            return Result.Success();
        await AddLedgerAsync(evt.TenantId, evt.InvoiceId, "ORDER_INVOICE",
            GstLedgerEntry.Output, evt.TaxableAmount, evt.CgstAmount, evt.SgstAmount,
            evt.IgstAmount, 0m, 0m, GstBooksService.PeriodOf(evt.OccurredAt),
            evt.InvoiceNumber, null, null, $"ORDER_INVOICE:{evt.InvoiceId}", ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ReturnRefunded evt, CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync($"ReturnRefunded:{evt.RefundId}", evt.TenantId, ct))
            return Result.Success();
        var period = GstBooksService.PeriodOf(evt.OccurredAt);
        if (evt.TaxableValue is null)
        {
            // No tax snapshot on the return lines: case it, never guess a split.
            var mismatch = ItcMismatchCase.Create(null, null, "", evt.ReturnId.ToString(),
                evt.Amount,
                "Return refund has no tax snapshot; GST credit note not issued until " +
                "the source tax split is recorded on the return lines.");
            mismatch.TenantId = evt.TenantId;
            _db.ItcMismatchCases.Add(mismatch);
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }
        var cgst = evt.CgstAmount ?? 0m; var sgst = evt.SgstAmount ?? 0m;
        var igst = evt.IgstAmount ?? 0m; var cess = evt.CessAmount ?? 0m;
        await AddLedgerAsync(evt.TenantId, evt.RefundId, "RETURN_REFUND",
            GstLedgerEntry.CreditNoteDirection, evt.TaxableValue.Value, cgst, sgst,
            igst, cess, 0m, period, null, null, null,
            $"RETURN_REFUND:{evt.RefundId}", ct);
        if (!await _db.GstCreditNotes.AnyAsync(n => n.RefundId == evt.RefundId, ct))
        {
            var number = $"CN-{period.Replace("-", "")}-{evt.RefundId.ToString("N")[..8]}";
            var note = GstCreditNote.Create(number, evt.ReturnId, evt.RefundId,
                evt.TaxableValue.Value, cgst, sgst, igst, cess, period);
            note.TenantId = evt.TenantId;
            _db.GstCreditNotes.Add(note);
            await _outbox.AddAsync("GstCreditNote", note.Id, nameof(GstCreditNoteIssued),
                new GstCreditNoteIssued(evt.TenantId, note.Id, evt.ReturnId,
                    evt.TaxableValue.Value, cgst, sgst, igst, period,
                    DateTimeOffset.UtcNow), ct);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ProcurementInvoiceApproved evt,
        CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync(
                $"ProcurementInvoiceApproved:{evt.InvoiceId}", evt.TenantId, ct))
            return Result.Success();
        var period = evt.InvoiceDate.HasValue
            ? $"{evt.InvoiceDate.Value.Year:D4}-{evt.InvoiceDate.Value.Month:D2}"
            : GstBooksService.PeriodOf(evt.OccurredAt);
        var tax = evt.TaxAmount ?? 0m;
        var registration = await _books.PrimaryRegistrationAsync(ct);

        // Split: explicit snapshot wins; else derive from supplier state vs
        // registration state (place of supply); else case it.
        decimal cgst = evt.CgstAmount ?? 0m, sgst = evt.SgstAmount ?? 0m,
            igst = evt.IgstAmount ?? 0m;
        if (cgst + sgst + igst == 0m && tax > 0)
        {
            if (evt.SupplierGstin is not null && GstinValidator.IsValid(evt.SupplierGstin)
                && registration is not null)
            {
                if (GstinValidator.StateCodeOf(evt.SupplierGstin) == registration.StateCode)
                {
                    cgst = Math.Round(tax / 2m, 2, MidpointRounding.AwayFromZero);
                    sgst = tax - cgst;
                }
                else
                {
                    igst = tax;
                }
            }
            else
            {
                var mismatch = ItcMismatchCase.Create(null, null,
                    evt.SupplierGstin ?? "", evt.InvoiceNumber, tax,
                    "Supplier GSTIN or own registration missing; ITC split not guessed.");
                mismatch.TenantId = evt.TenantId;
                _db.ItcMismatchCases.Add(mismatch);
            }
        }

        await AddLedgerAsync(evt.TenantId, evt.InvoiceId, "SUPPLIER_INVOICE",
            GstLedgerEntry.Input, evt.Amount - tax, cgst, sgst, igst, 0m, tax,
            period, evt.InvoiceNumber, registration?.StateCode, evt.SupplierGstin,
            $"SUPPLIER_INVOICE:{evt.InvoiceId}", ct);

        // ITC claim exactly once; composition tenants claim nothing.
        if (tax > 0 && registration?.Scheme != GstRegistration.Composition
            && !await _db.ItcClaims.AnyAsync(c => c.SupplierInvoiceId == evt.InvoiceId
                && c.Status == ItcClaim.Claimed, ct))
        {
            var claim = ItcClaim.Create(evt.InvoiceId, tax).Value!;
            claim.TenantId = evt.TenantId;
            claim.SetDetails(evt.SupplierGstin, evt.InvoiceNumber, evt.InvoiceDate,
                cgst, sgst, igst, period);
            _db.ItcClaims.Add(claim);
            await _outbox.AddAsync("ItcClaim", claim.Id, nameof(ItcClaimed),
                new ItcClaimed(evt.TenantId, claim.Id, evt.InvoiceId, tax,
                    DateTimeOffset.UtcNow), ct);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
