using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Refunds;

/// <summary>
/// Marks a PENDING or APPROVED refund failed — the payment was rejected, or
/// the refund is no longer wanted. A failed refund frees its amount against
/// the returned-value cap (a new refund can be created for the same amount)
/// and, if it was the outstanding refund, frees the return to take the
/// restock, dispose or exchange outcome instead.
/// </summary>
public sealed record FailRefundCommand(Guid ReturnId, Guid RefundId) : ICommand<RefundResponse>;

public sealed class FailRefundCommandValidator : AbstractValidator<FailRefundCommand>
{
    public FailRefundCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.RefundId).NotEmpty();
    }
}

public sealed class FailRefundCommandHandler
    : IRequestHandler<FailRefundCommand, Result<RefundResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;

    public FailRefundCommandHandler(IReturnRepository returns, IRefundRepository refunds,
        IUnitOfWork uow)
    {
        _returns = returns;
        _refunds = refunds;
        _uow = uow;
    }

    public async Task<Result<RefundResponse>> Handle(FailRefundCommand cmd,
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

        var failed = refund.Fail();
        if (failed.IsFailure)
        {
            return Result<RefundResponse>.Failure(failed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
