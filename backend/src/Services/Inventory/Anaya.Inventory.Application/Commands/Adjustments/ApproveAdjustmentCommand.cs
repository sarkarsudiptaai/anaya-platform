using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Adjustments;

/// <summary>
/// Approves a pending adjustment (PENDING_APPROVAL → APPROVED). The approver
/// is a person — the Api passes the authenticated user's id from the JWT;
/// handlers never know the current user.
/// </summary>
public sealed record ApproveAdjustmentCommand(Guid AdjustmentId, Guid ApprovedBy, bool HasHighTierApproval = false)
    : ICommand<StockAdjustmentResponse>;

public sealed class ApproveAdjustmentCommandValidator : AbstractValidator<ApproveAdjustmentCommand>
{
    public ApproveAdjustmentCommandValidator()
    {
        RuleFor(x => x.AdjustmentId).NotEmpty();
        RuleFor(x => x.ApprovedBy).NotEmpty();
    }
}

public sealed class ApproveAdjustmentCommandHandler : IRequestHandler<ApproveAdjustmentCommand, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly IUnitOfWork _uow;

    public ApproveAdjustmentCommandHandler(IStockAdjustmentRepository adjustments, IUnitOfWork uow)
    {
        _adjustments = adjustments;
        _uow = uow;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(ApproveAdjustmentCommand cmd, CancellationToken ct)
    {
        var adjustment = await _adjustments.GetByIdAsync(cmd.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.NotFound("StockAdjustment"));
        }

        var approved = adjustment.Approve(cmd.ApprovedBy, cmd.HasHighTierApproval);
        if (approved.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(approved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(adjustment));
    }
}
