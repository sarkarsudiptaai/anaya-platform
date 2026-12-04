using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.TaxSlabs;

public sealed record GetTaxSlabByIdQuery(Guid TaxSlabId) : IQuery<TaxSlabResponse>;

public sealed class GetTaxSlabByIdQueryValidator : AbstractValidator<GetTaxSlabByIdQuery>
{
    public GetTaxSlabByIdQueryValidator()
    {
        RuleFor(x => x.TaxSlabId).NotEmpty();
    }
}

public sealed class GetTaxSlabByIdQueryHandler : IRequestHandler<GetTaxSlabByIdQuery, Result<TaxSlabResponse>>
{
    private readonly ITaxSlabRepository _taxSlabs;

    public GetTaxSlabByIdQueryHandler(ITaxSlabRepository taxSlabs)
    {
        _taxSlabs = taxSlabs;
    }

    public async Task<Result<TaxSlabResponse>> Handle(GetTaxSlabByIdQuery query, CancellationToken ct)
    {
        var slab = await _taxSlabs.GetByIdAsync(query.TaxSlabId, ct);
        return slab is null
            ? Result<TaxSlabResponse>.Failure(Errors.NotFound($"Tax slab {query.TaxSlabId} was not found."))
            : Result<TaxSlabResponse>.Success(TaxSlabResponse.From(slab));
    }
}
