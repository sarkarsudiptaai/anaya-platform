using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Commands.SupplierInvoices;

/// <summary>Records an invoice received from a supplier (RECEIVED). No outbox event — Finance cares at match/approval, not at receipt.</summary>
public sealed record CreateSupplierInvoiceCommand(CreateSupplierInvoiceRequest Request) : ICommand<SupplierInvoiceResponse>;

public sealed class CreateSupplierInvoiceCommandValidator : AbstractValidator<CreateSupplierInvoiceCommand>
{
    public CreateSupplierInvoiceCommandValidator()
    {
        RuleFor(x => x.Request.InvoiceNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SupplierId).NotEmpty();
        RuleFor(x => x.Request.InvoiceDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.Amount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.TaxAmount).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateSupplierInvoiceCommandHandler : IRequestHandler<CreateSupplierInvoiceCommand, Result<SupplierInvoiceResponse>>
{
    private readonly ISupplierInvoiceRepository _invoices;
    private readonly ISupplierRepository _suppliers;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CreateSupplierInvoiceCommandHandler(ISupplierInvoiceRepository invoices,
        ISupplierRepository suppliers, IPurchaseOrderRepository orders, IUnitOfWork uow)
    {
        _invoices = invoices;
        _suppliers = suppliers;
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<SupplierInvoiceResponse>> Handle(CreateSupplierInvoiceCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (!await _suppliers.ExistsAsync(s => s.Id == request.SupplierId, ct))
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.Validation("Supplier does not exist."));
        }

        if (request.PoId.HasValue && !await _orders.ExistsAsync(o => o.Id == request.PoId.Value, ct))
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.Validation("Purchase order does not exist."));
        }

        // Slice 12 duplicate guard (S-E10.10): same supplier + invoice number
        // is a duplicate; the same number from another supplier is not.
        if (await _invoices.ExistsAsync(i => i.SupplierId == request.SupplierId
                && i.InvoiceNumber == request.InvoiceNumber, ct))
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.Conflict(
                $"Supplier invoice '{request.InvoiceNumber}' already exists for this supplier."));
        }

        var created = Domain.SupplierInvoice.Create(request.InvoiceNumber, request.SupplierId,
            request.PoId, request.InvoiceDate, request.Amount, request.TaxAmount);
        if (created.IsFailure)
        {
            return Result<SupplierInvoiceResponse>.Failure(created.Error!);
        }

        var invoice = created.Value!;
        _invoices.Add(invoice);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.Conflict($"Invoice number '{request.InvoiceNumber}' already exists."));
        }

        return Result<SupplierInvoiceResponse>.Success(SupplierInvoiceResponse.From(invoice));
    }
}
