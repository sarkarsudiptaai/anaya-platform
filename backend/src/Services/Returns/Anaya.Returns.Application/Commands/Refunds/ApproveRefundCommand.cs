using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Refunds;

/// <summary>
/// Approves a PENDING refund for processing — the review step that holds a
/// refund for a person to look at (anomaly A03 refund fraud). Approval moves
/// no money; processing is the separate next command.
/// </summary>
public sealed record ApproveRefundCommand(Guid ReturnId, Guid RefundId) : ICommand<RefundResponse>;

public sealed class ApproveRefundCommandValidator : AbstractValidator<ApproveRefundCommand>
{
    public ApproveRefundCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.RefundId).NotEmpty();
    }
}

public sealed class ApproveRefundCommandHandler
    : IRequestHandler<ApproveRefundCommand, Result<RefundResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;

    public ApproveRefundCommandHandler(IReturnRepository returns, IRefundRepository refunds,
        IUnitOfWork uow)
    {
        _returns = returns;
        _refunds = refunds;
        _uow = uow;
    }

    public async Task<Result<RefundResponse>> Handle(ApproveRefundCommand cmd,
        CancellationToken ct)
    {
        if (await _returns.GetByIdAsync(cmd.ReturnId, ct) is null)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Return"));
        }

        var refund = await _refunds.GetByIdAsync(cmd.RefundId, ct);
        if (refund is null || refund.ReturnId != cmd.ReturnId)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Refund"));
        }

        var approved = refund.Approve();
        if (approved.IsFailure)
        {
            return Result<RefundResponse>.Failure(approved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
