using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Allocations;

/// <summary>
/// Cancels a DRAFT or APPROVED allocation. Cancelling an approved allocation
/// releases the hold (the allocated bucket falls, available stock returns).
/// A completed or already-cancelled allocation cannot be cancelled.
/// </summary>
public sealed record CancelAllocationCommand(Guid AllocationId) : ICommand<StockAllocationResponse>;

public sealed class CancelAllocationCommandValidator : AbstractValidator<CancelAllocationCommand>
{
    public CancelAllocationCommandValidator()
    {
        RuleFor(x => x.AllocationId).NotEmpty();
    }
}

public sealed class CancelAllocationCommandHandler : IRequestHandler<CancelAllocationCommand, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;

    public CancelAllocationCommandHandler(IStockAllocationRepository allocations,
        IStockBalanceRepository balances, IUnitOfWork uow)
    {
        _allocations = allocations;
        _balances = balances;
        _uow = uow;
    }

    public async Task<Result<StockAllocationResponse>> Handle(CancelAllocationCommand cmd, CancellationToken ct)
    {
        var allocation = await _allocations.GetByIdAsync(cmd.AllocationId, ct);
        if (allocation is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockAllocation"));
        }

        var wasApproved = allocation.Status == Domain.StockAllocation.Approved;
        var cancelled = allocation.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(cancelled.Error!);
        }

        if (wasApproved)
        {
            var balance = await _balances.GetBySkuStoreAsync(allocation.SkuId, allocation.FromStoreId, ct);
            if (balance is null)
            {
                return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockBalance"));
            }

            var released = balance.ReleaseAllocated(allocation.Qty);
            if (released.IsFailure)
            {
                return Result<StockAllocationResponse>.Failure(released.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(allocation));
    }
}
