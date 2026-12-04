using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Balances;

/// <summary>Paged balance list, filterable by store or SKU.</summary>
public sealed record ListStockBalancesQuery(PaginationParams Paging, Guid? StoreId, Guid? SkuId)
    : IQuery<PagedResult<StockBalanceResponse>>;

public sealed class ListStockBalancesQueryValidator : AbstractValidator<ListStockBalancesQuery>
{
    public ListStockBalancesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
    }
}

public sealed class ListStockBalancesQueryHandler : IRequestHandler<ListStockBalancesQuery, Result<PagedResult<StockBalanceResponse>>>
{
    private readonly IStockBalanceRepository _balances;

    public ListStockBalancesQueryHandler(IStockBalanceRepository balances)
    {
        _balances = balances;
    }

    public async Task<Result<PagedResult<StockBalanceResponse>>> Handle(ListStockBalancesQuery query, CancellationToken ct)
    {
        var page = await _balances.ListAsync(b =>
            (!query.StoreId.HasValue || b.StoreId == query.StoreId.Value)
            && (!query.SkuId.HasValue || b.SkuId == query.SkuId.Value),
            query.Paging, ct);
        return Result<PagedResult<StockBalanceResponse>>.Success(new PagedResult<StockBalanceResponse>(
            page.Items.Select(StockBalanceResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
