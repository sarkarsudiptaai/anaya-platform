using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Categories;

public sealed record ListCategoriesQuery(PaginationParams Paging) : IQuery<PagedResult<CategoryResponse>>;

public sealed class ListCategoriesQueryValidator : AbstractValidator<ListCategoriesQuery>
{
    public ListCategoriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListCategoriesQueryHandler : IRequestHandler<ListCategoriesQuery, Result<PagedResult<CategoryResponse>>>
{
    private readonly ICategoryRepository _categories;

    public ListCategoriesQueryHandler(ICategoryRepository categories)
    {
        _categories = categories;
    }

    public async Task<Result<PagedResult<CategoryResponse>>> Handle(ListCategoriesQuery query, CancellationToken ct)
    {
        var page = await _categories.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<CategoryResponse>>.Success(new PagedResult<CategoryResponse>(
            page.Items.Select(CategoryResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
