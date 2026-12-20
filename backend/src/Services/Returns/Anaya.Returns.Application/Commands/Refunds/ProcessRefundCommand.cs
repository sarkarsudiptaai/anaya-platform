using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Refunds;

/// <summary>
/// Processes an APPROVED refund — the money actually goes back — and marks
/// the return REFUNDED. The return must still be UNDER_INSPECTION: if it has
/// already taken another outcome (restocked, exchanged, disposed), the refund
/// can no longer be processed and must be failed instead. Every line must be
/// fully accounted (restocked + disposed = returned, exactly as
/// MarkRestocked guards) before the money moves — refund is a single
/// outcome, so an unaccounted line would strand its goods in quarantine
/// (integration pass §7 option (i), adopted 2026-12-19). Emits
/// <c>ReturnRefunded</c> with the final returned lines: Finance settles the
/// money against it, and Inventory releases/disposes the returned goods
/// from the same event (L10).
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
    private readonly IReturnLineRepository _lines;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ProcessRefundCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IRefundRepository refunds, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _lines = lines;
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

        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (!ReturnHelpers.LinesFullyAccounted(lines))
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                "Every line must be fully accounted (restocked + disposed = returned) " +
                "before the refund can be processed."));
        }

        var storeId = ReturnHelpers.ReceivingStore(ret);
        if (storeId is null)
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                "This return has no receiving store recorded, so its outcome " +
                "cannot name the store Inventory must move stock in."));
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

        // Slice 12: tax reversal computed from the stored line tax snapshot,
        // pro-rated by this refund over the stored returned value. No tax
        // snapshot recorded -> nulls, and GST cases it (never guesses).
        var storedValue = ReturnHelpers.StoredReturnedValue(lines);
        var ratio = storedValue > 0 ? refund.Amount / storedValue : 0m;
        decimal? Prorate(decimal snapshot) => lines.Sum(l => l.TaxAmount) > 0
            ? Math.Round(snapshot * ratio, 2, MidpointRounding.AwayFromZero) : null;
        var cgst = Prorate(lines.Sum(l => l.CgstAmount));
        var sgst = Prorate(lines.Sum(l => l.SgstAmount));
        var igst = Prorate(lines.Sum(l => l.IgstAmount));
        var cess = Prorate(lines.Sum(l => l.CessAmount));
        var taxTotal = Prorate(lines.Sum(l => l.TaxAmount));
        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnRefunded),
            new ReturnRefunded(_tenant.TenantId, ret.Id, refund.Id, ret.SourceType,
                ret.SourceId, storeId.Value, refund.Amount, refund.Method,
                ReturnHelpers.ToLineItems(lines), DateTimeOffset.UtcNow,
                ret.CustomerId,
                taxTotal.HasValue ? refund.Amount - taxTotal.Value : null,
                cgst, sgst, igst, cess), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
