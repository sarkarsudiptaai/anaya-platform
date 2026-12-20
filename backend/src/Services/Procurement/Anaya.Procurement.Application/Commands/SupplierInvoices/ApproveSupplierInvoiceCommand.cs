using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierInvoices;

/// <summary>
/// Approves a matched invoice for payment (outbox
/// <c>ProcurementInvoiceApproved</c>). A mismatched invoice can only be
/// approved after a person resolved the mismatch — the approval gate, not the
/// match, is what unblocks payment.
/// </summary>
public sealed record ApproveSupplierInvoiceCommand(Guid InvoiceId) : ICommand<SupplierInvoiceResponse>;

public sealed class ApproveSupplierInvoiceCommandValidator : AbstractValidator<ApproveSupplierInvoiceCommand>
{
    public ApproveSupplierInvoiceCommandValidator()
    {
        RuleFor(x => x.InvoiceId).NotEmpty();
    }
}

public sealed class ApproveSupplierInvoiceCommandHandler : IRequestHandler<ApproveSupplierInvoiceCommand, Result<SupplierInvoiceResponse>>
{
    private readonly ISupplierInvoiceRepository _invoices;
    private readonly IThreeWayMatchRepository _matches;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly ISupplierRepository? _suppliers;

    public ApproveSupplierInvoiceCommandHandler(ISupplierInvoiceRepository invoices,
        IThreeWayMatchRepository matches, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant,
        ISupplierRepository? suppliers = null)
    {
        _invoices = invoices;
        _matches = matches;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _suppliers = suppliers;
    }

    public async Task<Result<SupplierInvoiceResponse>> Handle(ApproveSupplierInvoiceCommand cmd, CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(cmd.InvoiceId, ct);
        if (invoice is null)
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.NotFound($"Supplier invoice {cmd.InvoiceId} was not found."));
        }

        if (invoice.Status == Domain.SupplierInvoice.Mismatched)
        {
            var resolved = await _matches.ExistsAsync(m => m.InvoiceId == invoice.Id
                && m.ResolvedBy != null, ct);
            if (!resolved)
            {
                return Result<SupplierInvoiceResponse>.Failure(Errors.Validation(
                    "A mismatched invoice cannot be approved until a person resolves the mismatch."));
            }
        }

        var approved = invoice.Approve();
        if (approved.IsFailure)
        {
            return Result<SupplierInvoiceResponse>.Failure(approved.Error!);
        }

        // Slice 12: complete payload for Finance payable + GST ITC. Tax split
        // is not stored on the supplier invoice, so only the total tax from
        // the supplier document is carried; GST derives the split from the
        // supplier GSTIN state vs registration, or cases it.
        var supplier = _suppliers is null ? null
            : await _suppliers.GetByIdAsync(invoice.SupplierId, ct);
        await _outbox.AddAsync("SupplierInvoice", invoice.Id, nameof(ProcurementInvoiceApproved),
            new ProcurementInvoiceApproved(_tenant.TenantId, invoice.Id, invoice.InvoiceNumber,
                invoice.Amount, DateTimeOffset.UtcNow, invoice.SupplierId,
                invoice.TaxAmount, invoice.InvoiceDate, supplier?.Gstin), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<SupplierInvoiceResponse>.Success(SupplierInvoiceResponse.From(invoice));
    }
}
