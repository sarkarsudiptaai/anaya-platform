using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Picks;

/// <summary>Paged lines of one pick, in creation order.</summary>
public sealed record ListPickLinesQuery(PaginationParams Paging, Guid PickId)
    : IQuery<PagedResult<PickLineResponse>>;

public sealed class ListPickLinesQueryValidator : AbstractValidator<ListPickLinesQuery>
{
    public ListPickLinesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PickId).NotEmpty();
    }
}

public sealed class ListPickLinesQueryHandler
    : IRequestHandler<ListPickLinesQuery, Result<PagedResult<PickLineResponse>>>
{
    private readonly IPickLineRepository _lines;

    public ListPickLinesQueryHandler(IPickLineRepository lines)
    {
        _lines = lines;
    }

    public async Task<Result<PagedResult<PickLineResponse>>> Handle(ListPickLinesQuery query,
        CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.PickId == query.PickId, query.Paging, ct);
        return Result<PagedResult<PickLineResponse>>.Success(
            new PagedResult<PickLineResponse>(
                page.Items.Select(PickLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
