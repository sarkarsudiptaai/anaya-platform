using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Brands;

public sealed record ListBrandsQuery(PaginationParams Paging) : IQuery<PagedResult<BrandResponse>>;

public sealed class ListBrandsQueryValidator : AbstractValidator<ListBrandsQuery>
{
    public ListBrandsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListBrandsQueryHandler : IRequestHandler<ListBrandsQuery, Result<PagedResult<BrandResponse>>>
{
    private readonly IBrandRepository _brands;

    public ListBrandsQueryHandler(IBrandRepository brands)
    {
        _brands = brands;
    }

    public async Task<Result<PagedResult<BrandResponse>>> Handle(ListBrandsQuery query, CancellationToken ct)
    {
        var page = await _brands.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<BrandResponse>>.Success(new PagedResult<BrandResponse>(
            page.Items.Select(BrandResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
