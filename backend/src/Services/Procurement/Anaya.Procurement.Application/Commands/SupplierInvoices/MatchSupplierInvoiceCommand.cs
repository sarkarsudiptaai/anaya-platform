using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Commands.SupplierInvoices;

/// <summary>
/// Runs the 3-way match for an invoice against a posted goods receipt:
/// expected amount = Σ accepted quantity × PO unit cost over the receipt's
/// lines; variance = invoice amount − expected. Zero variance → MATCHED with
/// outbox <c>ProcurementInvoiceMatched</c>; anything else → MISMATCHED with
/// outbox <c>ProcurementInvoiceMismatch</c> (payment stays blocked until a
/// person resolves it). A mismatched invoice can be matched again.
/// </summary>
public sealed record MatchSupplierInvoiceCommand(Guid InvoiceId, MatchSupplierInvoiceRequest Request) : ICommand<ThreeWayMatchResponse>;

public sealed class MatchSupplierInvoiceCommandValidator : AbstractValidator<MatchSupplierInvoiceCommand>
{
    public MatchSupplierInvoiceCommandValidator()
    {
        RuleFor(x => x.InvoiceId).NotEmpty();
        RuleFor(x => x.Request.GrnId).NotEmpty();
    }
}

public sealed class MatchSupplierInvoiceCommandHandler : IRequestHandler<MatchSupplierInvoiceCommand, Result<ThreeWayMatchResponse>>
{
    private readonly ISupplierInvoiceRepository _invoices;
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _receiptLines;
    private readonly IPurchaseOrderLineRepository _poLines;
    private readonly IThreeWayMatchRepository _matches;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IProcurementDbContext? _db;

    public MatchSupplierInvoiceCommandHandler(ISupplierInvoiceRepository invoices,
        IGoodsReceiptRepository receipts, IGoodsReceiptLineRepository receiptLines,
        IPurchaseOrderLineRepository poLines, IThreeWayMatchRepository matches,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        IProcurementDbContext? db = null)
    {
        _invoices = invoices;
        _receipts = receipts;
        _receiptLines = receiptLines;
        _poLines = poLines;
        _matches = matches;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _db = db;
    }

    public async Task<Result<ThreeWayMatchResponse>> Handle(MatchSupplierInvoiceCommand cmd, CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(cmd.InvoiceId, ct);
        if (invoice is null)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.NotFound($"Supplier invoice {cmd.InvoiceId} was not found."));
        }

        if (invoice.Status is not (Domain.SupplierInvoice.Received or Domain.SupplierInvoice.Mismatched))
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Validation(
                $"Only a RECEIVED or MISMATCHED invoice can be matched (current status: {invoice.Status})."));
        }

        if (invoice.PoId is null)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Validation(
                "Invoice is not linked to a purchase order, so a 3-way match is not possible."));
        }

        var receipt = await _receipts.GetByIdAsync(cmd.Request.GrnId, ct);
        if (receipt is null)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Validation("Goods receipt does not exist."));
        }

        if (receipt.Status != Domain.GoodsReceipt.Posted)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Validation(
                $"Only a POSTED goods receipt can be matched (current status: {receipt.Status})."));
        }

        if (receipt.PoId != invoice.PoId.Value)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Validation(
                "Goods receipt does not belong to the invoice's purchase order."));
        }

        if (await _matches.ExistsAsync(m => m.PoId == invoice.PoId.Value
            && m.GrnId == receipt.Id && m.InvoiceId == invoice.Id, ct))
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Conflict(
                "This purchase order, goods receipt and invoice have already been matched."));
        }

        var receiptLines = await _receiptLines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        var poLines = await _poLines.ListAsync(l => l.PoId == invoice.PoId.Value,
            new PaginationParams(1, 500), ct);
        var poLineById = poLines.Items.ToDictionary(l => l.Id);

        decimal expected = 0;
        foreach (var line in receiptLines.Items)
        {
            if (!poLineById.TryGetValue(line.PoLineId, out var poLine))
            {
                return Result<ThreeWayMatchResponse>.Failure(Errors.Validation(
                    "Purchase order line does not exist."));
            }

            expected += line.QtyAccepted * poLine.UnitCost;
        }

        // Invoice Amount is the total including tax (Slice 12): expected is
        // goods value + the tax stated on the supplier document.
        expected += invoice.TaxAmount;
        var variance = invoice.Amount - expected;
        // Configurable tolerance (S-E10.14): within tolerance auto-matches
        // with the variance kept; outside cases as MISMATCH.
        var tolerance = _db is null ? null
            : await _db.MatchToleranceConfigs.FirstOrDefaultAsync(ct);
        var within = tolerance is not null
            && tolerance.WithinTolerance(variance, expected);
        var created = Domain.ThreeWayMatch.Create(invoice.PoId.Value, receipt.Id,
            invoice.Id, variance, within,
            within ? Math.Max(tolerance!.AmountTolerance,
                expected * tolerance.PercentTolerance / 100m) : null);
        if (created.IsFailure)
        {
            return Result<ThreeWayMatchResponse>.Failure(created.Error!);
        }

        var match = created.Value!;
        _matches.Add(match);

        if (match.Status == Domain.ThreeWayMatch.Matched)
        {
            var matched = invoice.MarkMatched();
            if (matched.IsFailure)
            {
                return Result<ThreeWayMatchResponse>.Failure(matched.Error!);
            }

            await _outbox.AddAsync("SupplierInvoice", invoice.Id, nameof(ProcurementInvoiceMatched),
                new ProcurementInvoiceMatched(_tenant.TenantId, invoice.Id, invoice.InvoiceNumber,
                    invoice.PoId.Value, receipt.Id, variance, DateTimeOffset.UtcNow), ct);
        }
        else
        {
            var mismatched = invoice.MarkMismatched();
            if (mismatched.IsFailure)
            {
                return Result<ThreeWayMatchResponse>.Failure(mismatched.Error!);
            }

            await _outbox.AddAsync("SupplierInvoice", invoice.Id, nameof(ProcurementInvoiceMismatch),
                new ProcurementInvoiceMismatch(_tenant.TenantId, invoice.Id, invoice.InvoiceNumber,
                    invoice.PoId.Value, receipt.Id, variance, DateTimeOffset.UtcNow), ct);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.Conflict(
                "This purchase order, goods receipt and invoice have already been matched."));
        }

        return Result<ThreeWayMatchResponse>.Success(ThreeWayMatchResponse.From(match));
    }
}
