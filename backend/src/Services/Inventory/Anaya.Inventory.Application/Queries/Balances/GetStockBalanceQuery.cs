using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Balances;

public sealed record GetStockBalanceQuery(Guid SkuId, Guid StoreId) : IQuery<StockBalanceResponse>;

public sealed class GetStockBalanceQueryValidator : AbstractValidator<GetStockBalanceQuery>
{
    public GetStockBalanceQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
    }
}

public sealed class GetStockBalanceQueryHandler : IRequestHandler<GetStockBalanceQuery, Result<StockBalanceResponse>>
{
    private readonly IStockBalanceRepository _balances;

    public GetStockBalanceQueryHandler(IStockBalanceRepository balances)
    {
        _balances = balances;
    }

    public async Task<Result<StockBalanceResponse>> Handle(GetStockBalanceQuery query, CancellationToken ct)
    {
        var balance = await _balances.GetBySkuStoreAsync(query.SkuId, query.StoreId, ct);
        if (balance is null)
        {
            return Result<StockBalanceResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        return Result<StockBalanceResponse>.Success(StockBalanceResponse.From(balance));
    }
}
