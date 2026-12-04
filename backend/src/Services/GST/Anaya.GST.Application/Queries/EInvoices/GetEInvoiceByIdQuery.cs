using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.EInvoices;

public sealed record GetEInvoiceByIdQuery(Guid EInvoiceId)
    : IQuery<EInvoiceResponse>;

public sealed class GetEInvoiceByIdQueryValidator
    : AbstractValidator<GetEInvoiceByIdQuery>
{
    public GetEInvoiceByIdQueryValidator()
    {
        RuleFor(x => x.EInvoiceId).NotEmpty();
    }
}

public sealed class GetEInvoiceByIdQueryHandler
    : IRequestHandler<GetEInvoiceByIdQuery, Result<EInvoiceResponse>>
{
    private readonly IEInvoiceRepository _invoices;

    public GetEInvoiceByIdQueryHandler(IEInvoiceRepository invoices)
    {
        _invoices = invoices;
    }

    public async Task<Result<EInvoiceResponse>> Handle(GetEInvoiceByIdQuery query,
        CancellationToken ct)
    {
        var invoice = await _invoices.GetByIdAsync(query.EInvoiceId, ct);
        if (invoice is null)
        {
            return Result<EInvoiceResponse>.Failure(Errors.NotFound("EInvoice"));
        }

        return Result<EInvoiceResponse>.Success(EInvoiceResponse.From(invoice));
    }
}
