using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.ReasonCodes;

/// <summary>
/// Deletes a reason code. Guarded: a code named on any adjustment returns 409
/// — adjustments store the code as text, and deleting it would orphan the
/// reference. Rename the code's usage first, or leave the code in place.
/// </summary>
public sealed record DeleteReasonCodeCommand(Guid ReasonCodeId) : ICommand;

public sealed class DeleteReasonCodeCommandValidator : AbstractValidator<DeleteReasonCodeCommand>
{
    public DeleteReasonCodeCommandValidator()
    {
        RuleFor(x => x.ReasonCodeId).NotEmpty();
    }
}

public sealed class DeleteReasonCodeCommandHandler : IRequestHandler<DeleteReasonCodeCommand, Result>
{
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly IUnitOfWork _uow;

    public DeleteReasonCodeCommandHandler(IReasonCodeRepository reasonCodes,
        IStockAdjustmentRepository adjustments, IUnitOfWork uow)
    {
        _reasonCodes = reasonCodes;
        _adjustments = adjustments;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteReasonCodeCommand cmd, CancellationToken ct)
    {
        var reasonCode = await _reasonCodes.GetByIdAsync(cmd.ReasonCodeId, ct);
        if (reasonCode is null)
        {
            return Result.Failure(Errors.NotFound("ReasonCode"));
        }

        if (await _adjustments.ExistsAsync(a => a.ReasonCode == reasonCode.Code, ct))
        {
            return Result.Failure(Errors.Conflict(
                $"Reason code {reasonCode.Code} is used by a stock adjustment and cannot be deleted."));
        }

        _reasonCodes.Remove(reasonCode);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
