using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Adds a line to a transfer: one SKU and how much is being sent. Allowed
/// only while the transfer is DRAFT — once dispatched, the lines are frozen
/// and receipt is recorded against them instead. No outbox event.
/// </summary>
public sealed record AddStockTransferLineCommand(Guid TransferId,
    AddStockTransferLineRequest Request) : ICommand<StockTransferLineResponse>;

public sealed class AddStockTransferLineCommandValidator
    : AbstractValidator<AddStockTransferLineCommand>
{
    public AddStockTransferLineCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class AddStockTransferLineCommandHandler
    : IRequestHandler<AddStockTransferLineCommand, Result<StockTransferLineResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IStockTransferLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public AddStockTransferLineCommandHandler(IStockTransferRepository transfers,
        IStockTransferLineRepository lines, IUnitOfWork uow)
    {
        _transfers = transfers;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<StockTransferLineResponse>> Handle(AddStockTransferLineCommand cmd,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferLineResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        if (transfer.Status != Domain.StockTransfer.Draft)
        {
            return Result<StockTransferLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT transfer (current status: {transfer.Status})."));
        }

        var created = Domain.StockTransferLine.Create(cmd.TransferId, cmd.Request.SkuId,
            cmd.Request.Qty);
        if (created.IsFailure)
        {
            return Result<StockTransferLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<StockTransferLineResponse>.Success(StockTransferLineResponse.From(line));
    }
}
