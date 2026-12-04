using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Allocations;

/// <summary>
/// Approves a DRAFT allocation: the hold is committed (the source balance's
/// allocated bucket grows, available stock falls by the same amount).
/// </summary>
public sealed record ApproveAllocationCommand(Guid AllocationId) : ICommand<StockAllocationResponse>;

public sealed class ApproveAllocationCommandValidator : AbstractValidator<ApproveAllocationCommand>
{
    public ApproveAllocationCommandValidator()
    {
        RuleFor(x => x.AllocationId).NotEmpty();
    }
}

public sealed class ApproveAllocationCommandHandler : IRequestHandler<ApproveAllocationCommand, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;

    public ApproveAllocationCommandHandler(IStockAllocationRepository allocations,
        IStockBalanceRepository balances, IUnitOfWork uow)
    {
        _allocations = allocations;
        _balances = balances;
        _uow = uow;
    }

    public async Task<Result<StockAllocationResponse>> Handle(ApproveAllocationCommand cmd, CancellationToken ct)
    {
        var allocation = await _allocations.GetByIdAsync(cmd.AllocationId, ct);
        if (allocation is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockAllocation"));
        }

        var approved = allocation.Approve();
        if (approved.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(approved.Error!);
        }

        var balance = await _balances.GetBySkuStoreAsync(allocation.SkuId, allocation.FromStoreId, ct);
        if (balance is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var allocated = balance.Allocate(allocation.Qty);
        if (allocated.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(allocated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(allocation));
    }
}
