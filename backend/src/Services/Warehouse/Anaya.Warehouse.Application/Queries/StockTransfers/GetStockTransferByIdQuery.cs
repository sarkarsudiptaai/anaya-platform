using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.StockTransfers;

public sealed record GetStockTransferByIdQuery(Guid TransferId)
    : IQuery<StockTransferResponse>;

public sealed class GetStockTransferByIdQueryValidator
    : AbstractValidator<GetStockTransferByIdQuery>
{
    public GetStockTransferByIdQueryValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
    }
}

public sealed class GetStockTransferByIdQueryHandler
    : IRequestHandler<GetStockTransferByIdQuery, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;

    public GetStockTransferByIdQueryHandler(IStockTransferRepository transfers)
    {
        _transfers = transfers;
    }

    public async Task<Result<StockTransferResponse>> Handle(GetStockTransferByIdQuery query,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(query.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
