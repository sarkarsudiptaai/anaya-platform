using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Allocations;

/// <summary>
/// Allocates stock from one store or warehouse to another store or sales
/// channel, checked against available stock at the source store. The
/// allocation starts DRAFT — the hold is committed only at approval, and the
/// stock moves only at completion. No outbox event at creation: the allocation
/// is an internal commitment until it completes (which emits
/// <c>InventoryTransferCompleted</c>).
/// </summary>
public sealed record CreateAllocationCommand(CreateAllocationRequest Request)
    : ICommand<StockAllocationResponse>;

public sealed class CreateAllocationCommandValidator : AbstractValidator<CreateAllocationCommand>
{
    public CreateAllocationCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.FromStoreId).NotEmpty();
        RuleFor(x => x.Request.ToStoreId).NotEmpty()
            .When(x => x.Request.ToStoreId.HasValue);
        RuleFor(x => x.Request).Must(r => !r.ToStoreId.HasValue || r.ToStoreId.Value != r.FromStoreId)
            .WithMessage("ToStoreId must differ from FromStoreId.");
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class CreateAllocationCommandHandler : IRequestHandler<CreateAllocationCommand, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public CreateAllocationCommandHandler(IStockAllocationRepository allocations,
        StockPostingService posting, IUnitOfWork uow)
    {
        _allocations = allocations;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result<StockAllocationResponse>> Handle(CreateAllocationCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var balance = await _posting.GetOrCreateBalanceAsync(request.SkuId, request.FromStoreId, ct);
        if (balance.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(balance.Error!);
        }

        if (request.Qty > balance.Value!.Available())
        {
            return Result<StockAllocationResponse>.Failure(Errors.Validation(
                $"Cannot allocate {request.Qty}: only {balance.Value!.Available()} is available at the source store."));
        }

        var created = Domain.StockAllocation.Create(request.SkuId, request.FromStoreId,
            request.ToStoreId, request.Channel, request.Qty, request.AtpRuleRef);
        if (created.IsFailure)
        {
            return Result<StockAllocationResponse>.Failure(created.Error!);
        }

        _allocations.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(created.Value!));
    }
}
