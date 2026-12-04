using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Adjustments;

/// <summary>Sends a DRAFT adjustment for approval (DRAFT → PENDING_APPROVAL).</summary>
public sealed record SubmitAdjustmentForApprovalCommand(Guid AdjustmentId)
    : ICommand<StockAdjustmentResponse>;

public sealed class SubmitAdjustmentForApprovalCommandValidator : AbstractValidator<SubmitAdjustmentForApprovalCommand>
{
    public SubmitAdjustmentForApprovalCommandValidator()
    {
        RuleFor(x => x.AdjustmentId).NotEmpty();
    }
}

public sealed class SubmitAdjustmentForApprovalCommandHandler : IRequestHandler<SubmitAdjustmentForApprovalCommand, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly IUnitOfWork _uow;

    public SubmitAdjustmentForApprovalCommandHandler(IStockAdjustmentRepository adjustments, IUnitOfWork uow)
    {
        _adjustments = adjustments;
        _uow = uow;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(SubmitAdjustmentForApprovalCommand cmd, CancellationToken ct)
    {
        var adjustment = await _adjustments.GetByIdAsync(cmd.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.NotFound("StockAdjustment"));
        }

        var submitted = adjustment.SubmitForApproval();
        if (submitted.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(submitted.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(adjustment));
    }
}
