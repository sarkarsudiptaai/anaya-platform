using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Stock;

/// <summary>
/// Moves stock between two stores: a TRANSFER_OUT ledger row at the source and
/// a TRANSFER_IN row at the destination, both in one transaction, plus
/// <c>InventoryTransferCompleted</c>. The source must have the quantity
/// available (reserved, allocated and quarantined stock cannot be transferred).
/// A repeated <c>IdempotencyKey</c> returns the original transfer instead of
/// moving the stock twice.
/// </summary>
public sealed record TransferStockCommand(TransferStockRequest Request) : ICommand<TransferStockResponse>;

public sealed class TransferStockCommandValidator : AbstractValidator<TransferStockCommand>
{
    public TransferStockCommandValidator()
    {
        RuleFor(x => x.Request.FromStoreId).NotEmpty();
        RuleFor(x => x.Request.ToStoreId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request).Must(r => r.ToStoreId != r.FromStoreId)
            .WithMessage("ToStoreId must differ from FromStoreId.");
    }
}

public sealed class TransferStockCommandHandler : IRequestHandler<TransferStockCommand, Result<TransferStockResponse>>
{
    private readonly IInventoryLedgerRepository _ledger;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public TransferStockCommandHandler(IInventoryLedgerRepository ledger, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _ledger = ledger;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<TransferStockResponse>> Handle(TransferStockCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        // Idempotency: the key is written on the TRANSFER_OUT row only (the
        // column is UNIQUE); the TRANSFER_IN row shares the same document id.
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var prior = await _ledger.ListAsync(l => l.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            var priorOut = prior.Items.FirstOrDefault();
            if (priorOut is not null)
            {
                var priorIn = await _ledger.ListAsync(
                    l => l.DocumentId == priorOut.DocumentId
                        && l.MovementType == Domain.InventoryLedger.TransferIn,
                    new PaginationParams(1, 1), ct);
                var inRow = priorIn.Items.FirstOrDefault();
                if (inRow is not null)
                {
                    return Result<TransferStockResponse>.Success(new TransferStockResponse(
                        priorOut.Id, inRow.Id, priorOut.SkuId, priorOut.StoreId, inRow.StoreId,
                        priorOut.Qty, priorOut.CreatedAt));
                }
            }
        }

        var transferId = Guid.NewGuid();
        var outRow = await _posting.PostOutAsync(request.SkuId, request.FromStoreId,
            "TRANSFER", transferId, null, request.Qty, null, request.BatchId,
            request.IdempotencyKey, ct);
        if (outRow.IsFailure)
        {
            return Result<TransferStockResponse>.Failure(outRow.Error!);
        }

        var inPosted = await _posting.PostInAsync(request.SkuId, request.ToStoreId,
            "TRANSFER", transferId, null, request.Qty, null, request.BatchId, null, ct);
        if (inPosted.IsFailure)
        {
            return Result<TransferStockResponse>.Failure(inPosted.Error!);
        }

        await _outbox.AddAsync("StockBalance", transferId, nameof(InventoryTransferCompleted),
            new InventoryTransferCompleted(_tenant.TenantId, request.SkuId, request.FromStoreId,
                request.ToStoreId, request.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<TransferStockResponse>.Success(new TransferStockResponse(
            outRow.Value!.Id, inPosted.Value!.Id, request.SkuId, request.FromStoreId,
            request.ToStoreId, request.Qty, outRow.Value!.CreatedAt));
    }
}
