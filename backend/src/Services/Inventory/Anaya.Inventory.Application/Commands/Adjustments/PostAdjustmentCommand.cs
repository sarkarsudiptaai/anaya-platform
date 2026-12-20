using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Adjustments;

/// <summary>
/// Posts an APPROVED adjustment: an ADJUSTMENT ledger row is written and the
/// balance moves by the signed delta, in one transaction, and
/// <c>InventoryStockAdjusted</c> is emitted. A negative delta that would take
/// physical stock below zero fails the whole posting — nothing is saved.
/// </summary>
public sealed record PostAdjustmentCommand(Guid AdjustmentId) : ICommand<StockAdjustmentResponse>;

public sealed class PostAdjustmentCommandValidator : AbstractValidator<PostAdjustmentCommand>
{
    public PostAdjustmentCommandValidator()
    {
        RuleFor(x => x.AdjustmentId).NotEmpty();
    }
}

public sealed class PostAdjustmentCommandHandler : IRequestHandler<PostAdjustmentCommand, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PostAdjustmentCommandHandler(IStockAdjustmentRepository adjustments,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _adjustments = adjustments;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(PostAdjustmentCommand cmd, CancellationToken ct)
    {
        var adjustment = await _adjustments.GetByIdAsync(cmd.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.NotFound("StockAdjustment"));
        }

        var posted = adjustment.Post();
        if (posted.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(posted.Error!);
        }

        var row = await _posting.PostAdjustmentAsync(adjustment.SkuId, adjustment.StoreId,
            "ADJUSTMENT", adjustment.Id, null, adjustment.QtyDelta, null, adjustment.BatchId, null, ct);
        if (row.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(row.Error!);
        }

        await _outbox.AddAsync("StockAdjustment", adjustment.Id, nameof(InventoryStockAdjusted),
            new InventoryStockAdjusted(_tenant.TenantId, adjustment.Id, adjustment.SkuId,
                adjustment.StoreId, adjustment.QtyDelta, adjustment.ReasonCode,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(adjustment));
    }
}
