using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Balances;

/// <summary>
/// Available to promise for one (SKU, store) pair:
/// <c>Available = Physical − Reserved − Allocated − Quarantined</c>.
/// In-transit stock is never promised. A pair with no movements at all has
/// zero everywhere — ATP 0, not a 404 — because a channel asking "can I sell
/// this?" needs a number, not an error.
/// </summary>
public sealed record GetAvailableToPromiseQuery(Guid SkuId, Guid StoreId)
    : IQuery<AvailableToPromiseResponse>;

public sealed class GetAvailableToPromiseQueryValidator : AbstractValidator<GetAvailableToPromiseQuery>
{
    public GetAvailableToPromiseQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
    }
}

public sealed class GetAvailableToPromiseQueryHandler : IRequestHandler<GetAvailableToPromiseQuery, Result<AvailableToPromiseResponse>>
{
    private readonly IStockBalanceRepository _balances;

    public GetAvailableToPromiseQueryHandler(IStockBalanceRepository balances)
    {
        _balances = balances;
    }

    public async Task<Result<AvailableToPromiseResponse>> Handle(GetAvailableToPromiseQuery query, CancellationToken ct)
    {
        var balance = await _balances.GetBySkuStoreAsync(query.SkuId, query.StoreId, ct);
        if (balance is null)
        {
            return Result<AvailableToPromiseResponse>.Success(new AvailableToPromiseResponse(
                query.SkuId, query.StoreId, 0, 0, 0, 0, 0));
        }

        return Result<AvailableToPromiseResponse>.Success(AvailableToPromiseResponse.From(balance));
    }
}
