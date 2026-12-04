using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.CycleCounts;

/// <summary>Paged lines of one cycle count, optionally filtered by SKU.</summary>
public sealed record ListCycleCountLinesQuery(Guid CycleCountId, PaginationParams Paging, Guid? SkuId)
    : IQuery<PagedResult<CycleCountLineResponse>>;

public sealed class ListCycleCountLinesQueryValidator : AbstractValidator<ListCycleCountLinesQuery>
{
    public ListCycleCountLinesQueryValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
    }
}

public sealed class ListCycleCountLinesQueryHandler : IRequestHandler<ListCycleCountLinesQuery, Result<PagedResult<CycleCountLineResponse>>>
{
    private readonly ICycleCountLineRepository _lines;

    public ListCycleCountLinesQueryHandler(ICycleCountLineRepository lines)
    {
        _lines = lines;
    }

    public async Task<Result<PagedResult<CycleCountLineResponse>>> Handle(ListCycleCountLinesQuery query, CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.CycleCountId == query.CycleCountId
                && (!query.SkuId.HasValue || l.SkuId == query.SkuId.Value),
            query.Paging, ct);
        return Result<PagedResult<CycleCountLineResponse>>.Success(new PagedResult<CycleCountLineResponse>(
            page.Items.Select(CycleCountLineResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
