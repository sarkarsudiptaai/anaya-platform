using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.SupplierReturns;

public sealed record GetSupplierReturnByIdQuery(Guid SupplierReturnId) : IQuery<SupplierReturnResponse>;

public sealed class GetSupplierReturnByIdQueryValidator : AbstractValidator<GetSupplierReturnByIdQuery>
{
    public GetSupplierReturnByIdQueryValidator()
    {
        RuleFor(x => x.SupplierReturnId).NotEmpty();
    }
}

public sealed class GetSupplierReturnByIdQueryHandler : IRequestHandler<GetSupplierReturnByIdQuery, Result<SupplierReturnResponse>>
{
    private readonly ISupplierReturnRepository _returns;

    public GetSupplierReturnByIdQueryHandler(ISupplierReturnRepository returns)
    {
        _returns = returns;
    }

    public async Task<Result<SupplierReturnResponse>> Handle(GetSupplierReturnByIdQuery query, CancellationToken ct)
    {
        var supplierReturn = await _returns.GetByIdAsync(query.SupplierReturnId, ct);
        if (supplierReturn is null)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.NotFound($"Supplier return {query.SupplierReturnId} was not found."));
        }

        return Result<SupplierReturnResponse>.Success(SupplierReturnResponse.From(supplierReturn));
    }
}
