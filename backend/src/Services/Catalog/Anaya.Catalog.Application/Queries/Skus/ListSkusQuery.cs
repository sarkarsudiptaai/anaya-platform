using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Skus;

/// <summary>Paged SKU list, optionally filtered by category and by code/name search.</summary>
public sealed record ListSkusQuery(PaginationParams Paging, Guid? CategoryId, string? Search)
    : IQuery<PagedResult<SkuResponse>>;

public sealed class ListSkusQueryValidator : AbstractValidator<ListSkusQuery>
{
    public ListSkusQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.CategoryId).NotEmpty().When(x => x.CategoryId.HasValue);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListSkusQueryHandler : IRequestHandler<ListSkusQuery, Result<PagedResult<SkuResponse>>>
{
    private readonly ISkuRepository _skus;

    public ListSkusQueryHandler(ISkuRepository skus)
    {
        _skus = skus;
    }

    public async Task<Result<PagedResult<SkuResponse>>> Handle(ListSkusQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = search is null
            ? query.CategoryId.HasValue
                ? await _skus.ListAsync(s => s.CategoryId == query.CategoryId.Value, query.Paging, ct)
                : await _skus.ListAsync(null, query.Paging, ct)
            : query.CategoryId.HasValue
                ? await _skus.ListAsync(s => s.CategoryId == query.CategoryId.Value
                    && (s.SkuCode.ToLower().Contains(search) || s.Name.ToLower().Contains(search)),
                    query.Paging, ct)
                : await _skus.ListAsync(s => s.SkuCode.ToLower().Contains(search)
                    || s.Name.ToLower().Contains(search), query.Paging, ct);
        return Result<PagedResult<SkuResponse>>.Success(new PagedResult<SkuResponse>(
            page.Items.Select(SkuResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
