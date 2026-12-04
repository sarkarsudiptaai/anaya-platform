using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.SupplierInvoices;

public sealed record GetSupplierInvoiceByIdQuery(Guid InvoiceId) : IQuery<SupplierInvoiceResponse>;

public sealed class GetSupplierInvoiceByIdQueryValidator : AbstractValidator<GetSupplierInvoiceByIdQuery>
{
    public GetSupplierInvoiceByIdQueryValidator()
    {
        RuleFor(x => x.InvoiceId).NotEmpty();
    }
}

public sealed class GetSupplierInvoiceByIdQueryHandler : IRequestHandler<GetSupplierInvoiceByIdQuery, Result<SupplierInvoiceResponse>>
{
    private readonly ISupplierInvoiceRepository _invoices;

    public GetSupplierInvoiceByIdQueryHandler(ISupplierInvoiceRepository invoices)
    {
        _invoices = invoices;
    }

    public async Task<Result<SupplierInvoiceResponse>> Handle(GetSupplierInvoiceByIdQuery query, CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(query.InvoiceId, ct);
        if (invoice is null)
        {
            return Result<SupplierInvoiceResponse>.Failure(Errors.NotFound($"Supplier invoice {query.InvoiceId} was not found."));
        }

        return Result<SupplierInvoiceResponse>.Success(SupplierInvoiceResponse.From(invoice));
    }
}
