using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierInvoices;

/// <summary>
/// Records an approved invoice as paid. This is the procurement-side record
/// only; the money movement itself is Finance's. No outbox event.
/// </summary>
public sealed record MarkSupplierInvoicePaidCommand(Guid InvoiceId) : ICommand<SupplierInvoiceResponse>;

public sealed class MarkSupplierInvoicePaidCommandValidator : AbstractValidator<MarkSupplierInvoicePaidCommand>
{
    public MarkSupplierInvoicePaidCommandValidator()
    {
        RuleFor(x => x.InvoiceId).NotEmpty();
    }
}

public sealed class MarkSupplierInvoicePaidCommandHandler : IRequestHandler<MarkSupplierInvoicePaidCommand, Result<SupplierInvoiceResponse>>
{
    private readonly ISupplierInvoiceRepository _invoices;
    private readonly IUnitOfWork _uow;

    public MarkSupplierInvoicePaidCommandHandler(ISupplierInvoiceRepository invoices, IUnitOfWork uow)
    {
        _invoices = invoices;
        _uow = uow;
    }

    public async Task<Result<SupplierInvoiceResponse>> Handle(MarkSupplierInvoicePaidCommand cmd, CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(cmd.InvoiceId, ct);
        if (invoice is null)
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.NotFound($"Supplier invoice {cmd.InvoiceId} was not found."));
        }

        var paid = invoice.MarkPaid();
        if (paid.IsFailure)
        {
            return Result<SupplierInvoiceResponse>.Failure(paid.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SupplierInvoiceResponse>.Success(SupplierInvoiceResponse.From(invoice));
    }
}
