using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.HsnMasters;

public sealed record ListHsnMastersQuery(PaginationParams Paging) : IQuery<PagedResult<HsnMasterResponse>>;

public sealed class ListHsnMastersQueryValidator : AbstractValidator<ListHsnMastersQuery>
{
    public ListHsnMastersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListHsnMastersQueryHandler : IRequestHandler<ListHsnMastersQuery, Result<PagedResult<HsnMasterResponse>>>
{
    private readonly IHsnMasterRepository _hsnMasters;

    public ListHsnMastersQueryHandler(IHsnMasterRepository hsnMasters)
    {
        _hsnMasters = hsnMasters;
    }

    public async Task<Result<PagedResult<HsnMasterResponse>>> Handle(ListHsnMastersQuery query, CancellationToken ct)
    {
        var page = await _hsnMasters.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<HsnMasterResponse>>.Success(new PagedResult<HsnMasterResponse>(
            page.Items.Select(HsnMasterResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
