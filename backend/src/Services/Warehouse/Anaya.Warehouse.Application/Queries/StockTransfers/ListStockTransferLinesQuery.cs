using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.StockTransfers;

/// <summary>Paged lines of one stock transfer, in creation order.</summary>
public sealed record ListStockTransferLinesQuery(PaginationParams Paging, Guid TransferId)
    : IQuery<PagedResult<StockTransferLineResponse>>;

public sealed class ListStockTransferLinesQueryValidator
    : AbstractValidator<ListStockTransferLinesQuery>
{
    public ListStockTransferLinesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.TransferId).NotEmpty();
    }
}

public sealed class ListStockTransferLinesQueryHandler
    : IRequestHandler<ListStockTransferLinesQuery, Result<PagedResult<StockTransferLineResponse>>>
{
    private readonly IStockTransferLineRepository _lines;

    public ListStockTransferLinesQueryHandler(IStockTransferLineRepository lines)
    {
        _lines = lines;
    }

    public async Task<Result<PagedResult<StockTransferLineResponse>>> Handle(
        ListStockTransferLinesQuery query, CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.TransferId == query.TransferId,
            query.Paging, ct);
        return Result<PagedResult<StockTransferLineResponse>>.Success(
            new PagedResult<StockTransferLineResponse>(
                page.Items.Select(StockTransferLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
