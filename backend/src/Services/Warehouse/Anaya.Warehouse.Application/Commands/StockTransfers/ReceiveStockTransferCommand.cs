using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Receives an IN_TRANSIT transfer at the destination store: records what
/// arrived per line and moves the transfer to RECEIVED. A short receipt
/// (QtyReceived below Qty) is allowed and recorded as-is — the shortfall is
/// an Exceptions-service concern, not a failure here; an over-receipt
/// (QtyReceived above Qty) is a 400. Every requested line must belong to
/// this transfer, and the request must cover every line of the transfer — a
/// partial receipt call that omits a line leaves that line unrecorded, so
/// the whole receipt is rejected. Emits
/// <c>WarehouseStockTransferReceived</c> carrying the received lines
/// (SkuId/QtyReceived, integration pass §8 L13) so Inventory posts exactly
/// what arrived into the destination store — a short receipt's difference
/// stays in neither store until Exceptions resolves it. Receipt moves no
/// stock by itself — Inventory owns quantities.
/// </summary>
public sealed record ReceiveStockTransferCommand(Guid TransferId,
    ReceiveStockTransferRequest Request) : ICommand<StockTransferResponse>;

public sealed class ReceiveStockTransferCommandValidator
    : AbstractValidator<ReceiveStockTransferCommand>
{
    public ReceiveStockTransferCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
        RuleFor(x => x.Request.Lines).NotEmpty()
            .WithMessage("At least one received line is required.");
        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.TransferLineId).NotEmpty();
            line.RuleFor(l => l.QtyReceived).GreaterThanOrEqualTo(0);
        });
    }
}

public sealed class ReceiveStockTransferCommandHandler
    : IRequestHandler<ReceiveStockTransferCommand, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IStockTransferLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReceiveStockTransferCommandHandler(IStockTransferRepository transfers,
        IStockTransferLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _transfers = transfers;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockTransferResponse>> Handle(ReceiveStockTransferCommand cmd,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        if (transfer.Status != Domain.StockTransfer.InTransit)
        {
            return Result<StockTransferResponse>.Failure(Errors.Validation(
                $"Only an IN_TRANSIT transfer can be received (current status: {transfer.Status})."));
        }

        var requestedIds = cmd.Request.Lines.Select(l => l.TransferLineId).ToList();
        if (requestedIds.Count != requestedIds.Distinct().Count())
        {
            return Result<StockTransferResponse>.Failure(Errors.Validation(
                "Each transfer line may appear only once in a receipt."));
        }

        var lines = new List<Domain.StockTransferLine>();
        foreach (var requested in cmd.Request.Lines)
        {
            var line = await _lines.GetByIdAsync(requested.TransferLineId, ct);
            if (line is null || line.TransferId != cmd.TransferId)
            {
                return Result<StockTransferResponse>.Failure(
                    Errors.NotFound("StockTransferLine"));
            }

            lines.Add(line);
        }

        var existing = await _lines.ListAsync(l => l.TransferId == cmd.TransferId,
            new PaginationParams(1, 100), ct);
        if (existing.Total != lines.Count)
        {
            return Result<StockTransferResponse>.Failure(Errors.Validation(
                "The receipt must cover every line of the transfer."));
        }

        foreach (var (line, requested) in lines.Zip(cmd.Request.Lines,
            (line, requested) => (line, requested)))
        {
            var recorded = line.RecordReceived(requested.QtyReceived);
            if (recorded.IsFailure)
            {
                return Result<StockTransferResponse>.Failure(recorded.Error!);
            }
        }

        var received = transfer.Receive();
        if (received.IsFailure)
        {
            return Result<StockTransferResponse>.Failure(received.Error!);
        }

        await _outbox.AddAsync("StockTransfer", transfer.Id,
            nameof(WarehouseStockTransferReceived),
            new WarehouseStockTransferReceived(_tenant.TenantId, transfer.Id,
                transfer.TransferNumber, transfer.FromStoreId, transfer.ToStoreId,
                lines.Select(l => new WarehouseStockTransferReceivedLineItem(
                    l.SkuId, l.QtyReceived)).ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
