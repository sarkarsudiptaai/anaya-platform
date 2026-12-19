using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Records the disposal outcome: an UNDER_INSPECTION return becomes DISPOSED.
/// Preconditions: at least one DISPOSE inspection exists, every line is fully
/// accounted (restocked + disposed equals returned), nothing was restocked
/// (a return with anything restocked takes the restock outcome instead, with
/// the disposed quantities carried in that event), something was disposed, and
/// no refund is outstanding. Emits <c>ReturnDisposed</c> with the final lines,
/// so Inventory can write the quarantined stock off without a follow-up read.
/// </summary>
public sealed record MarkDisposedCommand(Guid ReturnId) : ICommand<ReturnResponse>;

public sealed class MarkDisposedCommandValidator : AbstractValidator<MarkDisposedCommand>
{
    public MarkDisposedCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
    }
}

public sealed class MarkDisposedCommandHandler
    : IRequestHandler<MarkDisposedCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IInspectionRepository _inspections;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkDisposedCommandHandler(IReturnRepository returns, IReturnLineRepository lines,
        IInspectionRepository inspections, IRefundRepository refunds, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _lines = lines;
        _inspections = inspections;
        _refunds = refunds;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReturnResponse>> Handle(MarkDisposedCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                $"Only an UNDER_INSPECTION return can be marked disposed " +
                $"(current status: {ret.Status})."));
        }

        var inspections = await ReturnHelpers.ListAllInspectionsAsync(_inspections,
            cmd.ReturnId, ct);
        if (!inspections.Any(i => i.Result == Domain.Inspection.Dispose))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return cannot be marked disposed without a DISPOSE inspection."));
        }

        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (!ReturnHelpers.LinesFullyAccounted(lines))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "Every line must be fully accounted (restocked + disposed = returned) " +
                "before the return can be marked disposed."));
        }

        var storeId = ReturnHelpers.ReceivingStore(ret);
        if (storeId is null)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "This return has no receiving store recorded, so its outcome " +
                "cannot name the store Inventory must move stock in."));
        }

        if (lines.Sum(l => l.QtyRestocked) > 0)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with anything restocked cannot be marked disposed — " +
                "mark it restocked instead."));
        }

        if (lines.Sum(l => l.QtyDisposed) <= 0)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with nothing disposed cannot be marked disposed."));
        }

        if (await ReturnHelpers.HasOutstandingRefundAsync(_refunds, cmd.ReturnId, ct))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with a PENDING or APPROVED refund cannot be marked disposed."));
        }

        var marked = ret.MarkDisposed();
        if (marked.IsFailure)
        {
            return Result<ReturnResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnDisposed),
            new ReturnDisposed(_tenant.TenantId, ret.Id, ret.ReturnNumber, ret.SourceType,
                ret.SourceId, storeId.Value, ReturnHelpers.ToLineItems(lines),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
