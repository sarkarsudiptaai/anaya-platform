using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Boms;

/// <summary>Paged lines of one BOM.</summary>
public sealed record ListBomLinesQuery(Guid BomId, PaginationParams Paging) : IQuery<PagedResult<BomLineResponse>>;

public sealed class ListBomLinesQueryValidator : AbstractValidator<ListBomLinesQuery>
{
    public ListBomLinesQueryValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListBomLinesQueryHandler : IRequestHandler<ListBomLinesQuery, Result<PagedResult<BomLineResponse>>>
{
    private readonly IBomLineRepository _lines;

    public ListBomLinesQueryHandler(IBomLineRepository lines)
    {
        _lines = lines;
    }

    public async Task<Result<PagedResult<BomLineResponse>>> Handle(ListBomLinesQuery query, CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.BomId == query.BomId, query.Paging, ct);
        return Result<PagedResult<BomLineResponse>>.Success(new PagedResult<BomLineResponse>(
            page.Items.Select(BomLineResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
