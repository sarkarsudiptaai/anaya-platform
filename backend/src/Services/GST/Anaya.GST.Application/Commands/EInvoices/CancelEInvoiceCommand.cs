using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.EInvoices;

/// <summary>
/// Cancels a GENERATED e-invoice (GENERATED → CANCELLED). A cancelled
/// e-invoice stays cancelled; it is never edited or deleted. Emits
/// <c>EInvoiceCancelled</c>.
/// </summary>
public sealed record CancelEInvoiceCommand(Guid EInvoiceId)
    : ICommand<EInvoiceResponse>;

public sealed class CancelEInvoiceCommandValidator : AbstractValidator<CancelEInvoiceCommand>
{
    public CancelEInvoiceCommandValidator()
    {
        RuleFor(x => x.EInvoiceId).NotEmpty();
    }
}

public sealed class CancelEInvoiceCommandHandler
    : IRequestHandler<CancelEInvoiceCommand, Result<EInvoiceResponse>>
{
    private readonly IEInvoiceRepository _invoices;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CancelEInvoiceCommandHandler(IEInvoiceRepository invoices, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _invoices = invoices;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<EInvoiceResponse>> Handle(CancelEInvoiceCommand cmd,
        CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(cmd.EInvoiceId, ct);
        if (invoice is null)
        {
            return Result<EInvoiceResponse>.Failure(Errors.NotFound("EInvoice"));
        }

        var cancelled = invoice.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<EInvoiceResponse>.Failure(cancelled.Error!);
        }

        await _outbox.AddAsync("EInvoice", invoice.Id, nameof(EInvoiceCancelled),
            new EInvoiceCancelled(_tenant.TenantId, invoice.Id, invoice.InvoiceId,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<EInvoiceResponse>.Success(EInvoiceResponse.From(invoice));
    }
}
