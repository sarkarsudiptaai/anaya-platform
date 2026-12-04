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

    public ApproveSupplierInvoiceCommandHandler(ISupplierInvoiceRepository invoices,
        IThreeWayMatchRepository matches, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _invoices = invoices;
        _matches = matches;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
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

        await _outbox.AddAsync("SupplierInvoice", invoice.Id, nameof(ProcurementInvoiceApproved),
            new ProcurementInvoiceApproved(_tenant.TenantId, invoice.Id, invoice.InvoiceNumber,
                invoice.Amount, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<SupplierInvoiceResponse>.Success(SupplierInvoiceResponse.From(invoice));
    }
}
