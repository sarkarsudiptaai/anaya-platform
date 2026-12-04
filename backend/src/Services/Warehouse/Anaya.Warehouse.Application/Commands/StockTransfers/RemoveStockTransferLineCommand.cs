using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Removes a line from a transfer — correcting a mistake before dispatch.
/// Allowed only while the transfer is DRAFT; dispatched and received
/// transfers keep their lines as the record of what was sent and received.
/// </summary>
public sealed record RemoveStockTransferLineCommand(Guid TransferId, Guid TransferLineId)
    : ICommand;

public sealed class RemoveStockTransferLineCommandValidator
    : AbstractValidator<RemoveStockTransferLineCommand>
{
    public RemoveStockTransferLineCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
        RuleFor(x => x.TransferLineId).NotEmpty();
    }
}

public sealed class RemoveStockTransferLineCommandHandler
    : IRequestHandler<RemoveStockTransferLineCommand, Result>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IStockTransferLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveStockTransferLineCommandHandler(IStockTransferRepository transfers,
        IStockTransferLineRepository lines, IUnitOfWork uow)
    {
        _transfers = transfers;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveStockTransferLineCommand cmd, CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result.Failure(Errors.NotFound("StockTransfer"));
        }

        if (transfer.Status != Domain.StockTransfer.Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Lines can only be removed from a DRAFT transfer (current status: {transfer.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.TransferLineId, ct);
        if (line is null || line.TransferId != cmd.TransferId)
        {
            return Result.Failure(Errors.NotFound("StockTransferLine"));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
