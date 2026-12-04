using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Variants;

public sealed record ListVariantGroupsQuery(PaginationParams Paging) : IQuery<PagedResult<VariantGroupResponse>>;

public sealed class ListVariantGroupsQueryValidator : AbstractValidator<ListVariantGroupsQuery>
{
    public ListVariantGroupsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListVariantGroupsQueryHandler
    : IRequestHandler<ListVariantGroupsQuery, Result<PagedResult<VariantGroupResponse>>>
{
    private readonly IVariantGroupRepository _groups;

    public ListVariantGroupsQueryHandler(IVariantGroupRepository groups)
    {
        _groups = groups;
    }

    public async Task<Result<PagedResult<VariantGroupResponse>>> Handle(ListVariantGroupsQuery query, CancellationToken ct)
    {
        var page = await _groups.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<VariantGroupResponse>>.Success(new PagedResult<VariantGroupResponse>(
            page.Items.Select(VariantGroupResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
