using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.TaxSlabs;

public sealed record ListTaxSlabsQuery(PaginationParams Paging) : IQuery<PagedResult<TaxSlabResponse>>;

public sealed class ListTaxSlabsQueryValidator : AbstractValidator<ListTaxSlabsQuery>
{
    public ListTaxSlabsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListTaxSlabsQueryHandler : IRequestHandler<ListTaxSlabsQuery, Result<PagedResult<TaxSlabResponse>>>
{
    private readonly ITaxSlabRepository _taxSlabs;

    public ListTaxSlabsQueryHandler(ITaxSlabRepository taxSlabs)
    {
        _taxSlabs = taxSlabs;
    }

    public async Task<Result<PagedResult<TaxSlabResponse>>> Handle(ListTaxSlabsQuery query, CancellationToken ct)
    {
        var page = await _taxSlabs.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<TaxSlabResponse>>.Success(new PagedResult<TaxSlabResponse>(
            page.Items.Select(TaxSlabResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
