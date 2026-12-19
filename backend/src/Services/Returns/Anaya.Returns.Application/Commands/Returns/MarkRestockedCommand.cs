using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Records the restock outcome: an UNDER_INSPECTION return becomes RESTOCKED.
/// Preconditions, all checked here so the outcome can never be recorded on
/// uninspected or unaccounted goods: at least one RESTOCK inspection exists,
/// every line is fully accounted (restocked + disposed equals returned),
/// something was actually restocked, and no refund is outstanding (a return
/// with money in flight cannot take the restock outcome — the refund is the
/// outcome instead). Emits <c>ReturnRestocked</c> with the final lines, so
/// Inventory can post the restocked quantities back and write off the
/// disposed ones without a follow-up read.
/// </summary>
public sealed record MarkRestockedCommand(Guid ReturnId) : ICommand<ReturnResponse>;

public sealed class MarkRestockedCommandValidator : AbstractValidator<MarkRestockedCommand>
{
    public MarkRestockedCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
    }
}

public sealed class MarkRestockedCommandHandler
    : IRequestHandler<MarkRestockedCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IInspectionRepository _inspections;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkRestockedCommandHandler(IReturnRepository returns, IReturnLineRepository lines,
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

    public async Task<Result<ReturnResponse>> Handle(MarkRestockedCommand cmd,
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
                $"Only an UNDER_INSPECTION return can be marked restocked " +
                $"(current status: {ret.Status})."));
        }

        var inspections = await ReturnHelpers.ListAllInspectionsAsync(_inspections,
            cmd.ReturnId, ct);
        if (!inspections.Any(i => i.Result == Domain.Inspection.Restock))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return cannot be marked restocked without a RESTOCK inspection."));
        }

        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (!ReturnHelpers.LinesFullyAccounted(lines))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "Every line must be fully accounted (restocked + disposed = returned) " +
                "before the return can be marked restocked."));
        }

        var storeId = ReturnHelpers.ReceivingStore(ret);
        if (storeId is null)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "This return has no receiving store recorded, so its outcome " +
                "cannot name the store Inventory must move stock in."));
        }

        if (lines.Sum(l => l.QtyRestocked) <= 0)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with nothing restocked cannot be marked restocked — " +
                "mark it disposed instead."));
        }

        if (await ReturnHelpers.HasOutstandingRefundAsync(_refunds, cmd.ReturnId, ct))
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with a PENDING or APPROVED refund cannot be marked restocked."));
        }

        var marked = ret.MarkRestocked();
        if (marked.IsFailure)
        {
            return Result<ReturnResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnRestocked),
            new ReturnRestocked(_tenant.TenantId, ret.Id, ret.ReturnNumber, ret.SourceType,
                ret.SourceId, storeId.Value, ReturnHelpers.ToLineItems(lines),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
