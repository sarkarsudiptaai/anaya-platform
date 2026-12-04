using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Putaways;

/// <summary>Paged lines of one putaway, in creation order.</summary>
public sealed record ListPutawayLinesQuery(PaginationParams Paging, Guid PutawayId)
    : IQuery<PagedResult<PutawayLineResponse>>;

public sealed class ListPutawayLinesQueryValidator : AbstractValidator<ListPutawayLinesQuery>
{
    public ListPutawayLinesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PutawayId).NotEmpty();
    }
}

public sealed class ListPutawayLinesQueryHandler
    : IRequestHandler<ListPutawayLinesQuery, Result<PagedResult<PutawayLineResponse>>>
{
    private readonly IPutawayLineRepository _lines;

    public ListPutawayLinesQueryHandler(IPutawayLineRepository lines)
    {
        _lines = lines;
    }

    public async Task<Result<PagedResult<PutawayLineResponse>>> Handle(
        ListPutawayLinesQuery query, CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.PutawayId == query.PutawayId,
            query.Paging, ct);
        return Result<PagedResult<PutawayLineResponse>>.Success(
            new PagedResult<PutawayLineResponse>(
                page.Items.Select(PutawayLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
