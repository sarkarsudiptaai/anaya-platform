using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Refunds;

/// <summary>
/// Processes an APPROVED refund — the money actually goes back — and marks
/// the return REFUNDED. The return must still be UNDER_INSPECTION: if it has
/// already taken another outcome (restocked, exchanged, disposed), the refund
/// can no longer be processed and must be failed instead. Emits
/// <c>ReturnRefunded</c>, the event Finance settles against.
/// </summary>
public sealed record ProcessRefundCommand(Guid ReturnId, Guid RefundId) : ICommand<RefundResponse>;

public sealed class ProcessRefundCommandValidator : AbstractValidator<ProcessRefundCommand>
{
    public ProcessRefundCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.RefundId).NotEmpty();
    }
}

public sealed class ProcessRefundCommandHandler
    : IRequestHandler<ProcessRefundCommand, Result<RefundResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ProcessRefundCommandHandler(IReturnRepository returns, IRefundRepository refunds,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _refunds = refunds;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<RefundResponse>> Handle(ProcessRefundCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Return"));
        }

        var refund = await _refunds.GetByIdAsync(cmd.RefundId, ct);
        if (refund is null || refund.ReturnId != cmd.ReturnId)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Refund"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                $"A refund can only be processed while the return is UNDER_INSPECTION " +
                $"(current status: {ret.Status})."));
        }

        var processed = refund.Process(DateTimeOffset.UtcNow);
        if (processed.IsFailure)
        {
            return Result<RefundResponse>.Failure(processed.Error!);
        }

        var marked = ret.MarkRefunded();
        if (marked.IsFailure)
        {
            return Result<RefundResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnRefunded),
            new ReturnRefunded(_tenant.TenantId, ret.Id, refund.Id, ret.SourceType,
                ret.SourceId, ret.StoreId, refund.Amount, refund.Method,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
