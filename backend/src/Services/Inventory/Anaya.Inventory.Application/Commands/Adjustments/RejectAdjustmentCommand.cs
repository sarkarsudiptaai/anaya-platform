using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Adjustments;

/// <summary>Rejects a pending adjustment (PENDING_APPROVAL → REJECTED). A rejected adjustment is terminal and never posts.</summary>
public sealed record RejectAdjustmentCommand(Guid AdjustmentId) : ICommand<StockAdjustmentResponse>;

public sealed class RejectAdjustmentCommandValidator : AbstractValidator<RejectAdjustmentCommand>
{
    public RejectAdjustmentCommandValidator()
    {
        RuleFor(x => x.AdjustmentId).NotEmpty();
    }
}

public sealed class RejectAdjustmentCommandHandler : IRequestHandler<RejectAdjustmentCommand, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly IUnitOfWork _uow;

    public RejectAdjustmentCommandHandler(IStockAdjustmentRepository adjustments, IUnitOfWork uow)
    {
        _adjustments = adjustments;
        _uow = uow;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(RejectAdjustmentCommand cmd, CancellationToken ct)
    {
        var adjustment = await _adjustments.GetByIdAsync(cmd.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.NotFound("StockAdjustment"));
        }

        var rejected = adjustment.Reject();
        if (rejected.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(rejected.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(adjustment));
    }
}
