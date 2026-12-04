using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Cancels a DRAFT transfer — the move is not going to happen. Once a
/// transfer is in transit it must be received, not cancelled: cancelling
/// would strand stock between stores with no record of where it is. No
/// outbox event: a cancellation is the absence of a transfer.
/// </summary>
public sealed record CancelStockTransferCommand(Guid TransferId)
    : ICommand<StockTransferResponse>;

public sealed class CancelStockTransferCommandValidator
    : AbstractValidator<CancelStockTransferCommand>
{
    public CancelStockTransferCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
    }
}

public sealed class CancelStockTransferCommandHandler
    : IRequestHandler<CancelStockTransferCommand, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IUnitOfWork _uow;

    public CancelStockTransferCommandHandler(IStockTransferRepository transfers,
        IUnitOfWork uow)
    {
        _transfers = transfers;
        _uow = uow;
    }

    public async Task<Result<StockTransferResponse>> Handle(CancelStockTransferCommand cmd,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        var cancelled = transfer.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<StockTransferResponse>.Failure(cancelled.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
