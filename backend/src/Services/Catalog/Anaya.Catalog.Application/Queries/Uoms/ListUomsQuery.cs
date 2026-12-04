using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Uoms;

public sealed record ListUomsQuery(PaginationParams Paging) : IQuery<PagedResult<UomResponse>>;

public sealed class ListUomsQueryValidator : AbstractValidator<ListUomsQuery>
{
    public ListUomsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListUomsQueryHandler : IRequestHandler<ListUomsQuery, Result<PagedResult<UomResponse>>>
{
    private readonly IUomRepository _uoms;

    public ListUomsQueryHandler(IUomRepository uoms)
    {
        _uoms = uoms;
    }

    public async Task<Result<PagedResult<UomResponse>>> Handle(ListUomsQuery query, CancellationToken ct)
    {
        var page = await _uoms.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<UomResponse>>.Success(new PagedResult<UomResponse>(
            page.Items.Select(UomResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
