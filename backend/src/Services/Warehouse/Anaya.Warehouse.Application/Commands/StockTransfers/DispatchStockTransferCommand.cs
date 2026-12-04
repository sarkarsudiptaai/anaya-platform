using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Dispatches a DRAFT transfer: the stock leaves the source store. Requires
/// at least one line — an empty transfer cannot be dispatched. Emits
/// <c>WarehouseStockTransferDispatched</c>. Dispatch moves no stock by
/// itself — Inventory owns quantities; this records the physical handover.
/// </summary>
public sealed record DispatchStockTransferCommand(Guid TransferId)
    : ICommand<StockTransferResponse>;

public sealed class DispatchStockTransferCommandValidator
    : AbstractValidator<DispatchStockTransferCommand>
{
    public DispatchStockTransferCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
    }
}

public sealed class DispatchStockTransferCommandHandler
    : IRequestHandler<DispatchStockTransferCommand, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IStockTransferLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DispatchStockTransferCommandHandler(IStockTransferRepository transfers,
        IStockTransferLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _transfers = transfers;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockTransferResponse>> Handle(DispatchStockTransferCommand cmd,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        if (!await _lines.ExistsAsync(l => l.TransferId == cmd.TransferId, ct))
        {
            return Result<StockTransferResponse>.Failure(Errors.Validation(
                "A transfer with no lines cannot be dispatched."));
        }

        var dispatched = transfer.Dispatch();
        if (dispatched.IsFailure)
        {
            return Result<StockTransferResponse>.Failure(dispatched.Error!);
        }

        await _outbox.AddAsync("StockTransfer", transfer.Id,
            nameof(WarehouseStockTransferDispatched),
            new WarehouseStockTransferDispatched(_tenant.TenantId, transfer.Id,
                transfer.TransferNumber, transfer.FromStoreId, transfer.ToStoreId,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
