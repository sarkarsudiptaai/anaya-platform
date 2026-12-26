using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Slice A: cancels a RECEIVED/UNDER_INSPECTION return (no outcome yet).
/// Refused when a refund is outstanding or any line was already
/// restocked/disposed — that is an outcome, reversed by a new document.
/// Emits <c>ReturnCancelled</c> so Inventory releases quarantine.
/// </summary>
public sealed record CancelReturnCommand(Guid ReturnId) : ICommand<ReturnResponse>;

public sealed class CancelReturnCommandValidator : AbstractValidator<CancelReturnCommand>
{
    public CancelReturnCommandValidator() => RuleFor(x => x.ReturnId).NotEmpty();
}

public sealed class CancelReturnCommandHandler
    : IRequestHandler<CancelReturnCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CancelReturnCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IRefundRepository refunds,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns; _lines = lines; _refunds = refunds;
        _uow = uow; _outbox = outbox; _tenant = tenant;
    }

    public async Task<Result<ReturnResponse>> Handle(CancelReturnCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
            return Result<ReturnResponse>.Failure(Errors.NotFound("Return"));
        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (lines.Any(l => l.QtyRestocked > 0 || l.QtyDisposed > 0))
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "Lines already restocked/disposed cannot be cancelled."));
        if (await ReturnHelpers.HasOutstandingRefundAsync(_refunds, cmd.ReturnId, ct))
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with a PENDING or APPROVED refund cannot be cancelled."));
        var storeId = ReturnHelpers.ReceivingStore(ret);
        if (storeId is null && lines.Count > 0)
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "This return has no receiving store recorded, so Inventory " +
                "cannot release its quarantine."));
        var cancelled = ret.Cancel();
        if (cancelled.IsFailure)
            return Result<ReturnResponse>.Failure(cancelled.Error!);
        if (storeId is not null && lines.Count > 0)
            await _outbox.AddAsync("Return", ret.Id, nameof(ReturnCancelled),
                new ReturnCancelled(_tenant.TenantId, ret.Id, ret.ReturnNumber,
                    ret.SourceType, ret.SourceId, storeId.Value,
                    ReturnHelpers.ToLineItems(lines), DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
