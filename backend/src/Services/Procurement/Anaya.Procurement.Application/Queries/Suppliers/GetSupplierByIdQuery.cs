using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.Suppliers;

public sealed record GetSupplierByIdQuery(Guid SupplierId) : IQuery<SupplierResponse>;

public sealed class GetSupplierByIdQueryValidator : AbstractValidator<GetSupplierByIdQuery>
{
    public GetSupplierByIdQueryValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
    }
}

public sealed class GetSupplierByIdQueryHandler : IRequestHandler<GetSupplierByIdQuery, Result<SupplierResponse>>
{
    private readonly ISupplierRepository _suppliers;

    public GetSupplierByIdQueryHandler(ISupplierRepository suppliers)
    {
        _suppliers = suppliers;
    }

    public async Task<Result<SupplierResponse>> Handle(GetSupplierByIdQuery query, CancellationToken ct)
    {
        var supplier = await _suppliers.GetByIdAsync(query.SupplierId, ct);
        if (supplier is null)
        {
            return Result<SupplierResponse>.Failure(Errors.NotFound($"Supplier {query.SupplierId} was not found."));
        }

        return Result<SupplierResponse>.Success(SupplierResponse.From(supplier));
    }
}
