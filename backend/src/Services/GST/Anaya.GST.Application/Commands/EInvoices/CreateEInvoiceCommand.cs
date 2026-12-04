using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Commands.EInvoices;

/// <summary>
/// Records an issued e-invoice for a sales invoice. The IRN, when given,
/// is unique per tenant — a duplicate returns 409. This records the
/// document; it does not call any government portal (external integration,
/// placeholders only). Emits <c>EInvoiceIssued</c>.
/// </summary>
public sealed record CreateEInvoiceCommand(CreateEInvoiceRequest Request)
    : ICommand<EInvoiceResponse>;

public sealed class CreateEInvoiceCommandValidator : AbstractValidator<CreateEInvoiceCommand>
{
    public CreateEInvoiceCommandValidator()
    {
        RuleFor(x => x.Request.InvoiceId).NotEmpty();
        RuleFor(x => x.Request.Irn).MaximumLength(64);
        RuleFor(x => x.Request.AckNumber).MaximumLength(64);
    }
}

public sealed class CreateEInvoiceCommandHandler
    : IRequestHandler<CreateEInvoiceCommand, Result<EInvoiceResponse>>
{
    private readonly IEInvoiceRepository _invoices;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateEInvoiceCommandHandler(IEInvoiceRepository invoices, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _invoices = invoices;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<EInvoiceResponse>> Handle(CreateEInvoiceCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (request.Irn is not null
            && await _invoices.ExistsAsync(i => i.Irn == request.Irn, ct))
        {
            return Result<EInvoiceResponse>.Failure(Errors.Conflict(
                $"E-invoice with IRN {request.Irn} already exists."));
        }

        var created = Domain.EInvoice.Create(request.InvoiceId, request.Irn,
            request.AckNumber, request.AckDate);
        if (created.IsFailure)
        {
            return Result<EInvoiceResponse>.Failure(created.Error!);
        }

        var invoice = created.Value!;
        _invoices.Add(invoice);

        await _outbox.AddAsync("EInvoice", invoice.Id, nameof(EInvoiceIssued),
            new EInvoiceIssued(_tenant.TenantId, invoice.Id, invoice.InvoiceId,
                invoice.Irn, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<EInvoiceResponse>.Failure(Errors.Conflict(
                $"E-invoice with IRN {request.Irn} already exists."));
        }

        return Result<EInvoiceResponse>.Success(EInvoiceResponse.From(invoice));
    }
}
