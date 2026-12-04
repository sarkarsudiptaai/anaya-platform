using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Allocations;

/// <summary>
/// Completes an APPROVED allocation: the allocated hold lifts, the stock moves
/// physically (TRANSFER_OUT at the source, TRANSFER_IN at the destination, one
/// transaction), and <c>InventoryTransferCompleted</c> is emitted. An
/// allocation with no destination store cannot complete — it is a channel
/// earmark.
/// </summary>
public sealed record CompleteAllocationCommand(Guid AllocationId) : ICommand<StockAllocationResponse>;

public sealed class CompleteAllocationCommandValidator : AbstractValidator<CompleteAllocationCommand>
{
    public CompleteAllocationCommandValidator()
    {
        RuleFor(x => x.AllocationId).NotEmpty();
    }
}

public sealed class CompleteAllocationCommandHandler : IRequestHandler<CompleteAllocationCommand, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteAllocationCommandHandler(IStockAllocationRepository allocations,
        IStockBalanceRepository balances, StockPostingService posting, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _allocations = allocations;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockAllocationResponse>> Handle(CompleteAllocationCommand cmd, CancellationToken ct)
    {
        var allocation = await _allocations.GetByIdAsync(cmd.AllocationId, ct);
        if (allocation is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockAllocation"));
        }

        var completed = allocation.Complete();
        if (completed.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(completed.Error!);
        }

        var source = await _balances.GetBySkuStoreAsync(allocation.SkuId, allocation.FromStoreId, ct);
        if (source is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var shipped = source.CompleteAllocated(allocation.Qty);
        if (shipped.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(shipped.Error!);
        }

        // The source balance move already happened above; these only write the audit rows.
        var outRow = await _posting.PostLedgerOnlyAsync(allocation.SkuId, allocation.FromStoreId,
            "ALLOCATION", allocation.Id, null, Domain.InventoryLedger.TransferOut,
            allocation.Qty, null, null, null);
        if (outRow.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(outRow.Error!);
        }

        var inRow = await _posting.PostInAsync(allocation.SkuId, allocation.ToStoreId!.Value,
            "ALLOCATION", allocation.Id, null, allocation.Qty, null, null, null, ct);
        if (inRow.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(inRow.Error!);
        }

        await _outbox.AddAsync("StockAllocation", allocation.Id, nameof(InventoryTransferCompleted),
            new InventoryTransferCompleted(_tenant.TenantId, allocation.SkuId,
                allocation.FromStoreId, allocation.ToStoreId!.Value, allocation.Qty,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(allocation));
    }
}
