using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Exchanges;

/// <summary>
/// Creates an exchange for a return — a replacement item for the returned
/// goods — and marks the return EXCHANGED. The return must be UNDER_INSPECTION
/// with at least one inspection recorded, every line fully accounted
/// (restocked + disposed = returned, exactly as MarkRestocked guards), and
/// no refund outstanding (a return with money in flight cannot take the
/// exchange outcome). The fully-accounted guard (integration pass §7 option
/// (i), adopted 2026-12-19) is what stops the returned goods stranding in
/// quarantine: exchange is a single outcome, so the disposition must be
/// final before it is taken. The price difference is positive when the
/// customer pays extra and negative when the customer is owed money. Emits
/// <c>ReturnExchanged</c> with the final returned lines, so Inventory can
/// release/dispose the returned goods and post the replacement item out
/// (L9), and Finance can settle the difference.
/// </summary>
public sealed record CreateExchangeCommand(Guid ReturnId, CreateExchangeRequest Request)
    : ICommand<ExchangeResponse>;

public sealed class CreateExchangeCommandValidator : AbstractValidator<CreateExchangeCommand>
{
    public CreateExchangeCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Request.NewSkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class CreateExchangeCommandHandler
    : IRequestHandler<CreateExchangeCommand, Result<ExchangeResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IInspectionRepository _inspections;
    private readonly IRefundRepository _refunds;
    private readonly IExchangeRepository _exchanges;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateExchangeCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IInspectionRepository inspections,
        IRefundRepository refunds, IExchangeRepository exchanges, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _lines = lines;
        _inspections = inspections;
        _refunds = refunds;
        _exchanges = exchanges;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExchangeResponse>> Handle(CreateExchangeCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ExchangeResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<ExchangeResponse>.Failure(Errors.Validation(
                $"Exchanges can only be created while the return is UNDER_INSPECTION " +
                $"(current status: {ret.Status})."));
        }

        if (!await _inspections.ExistsAsync(i => i.ReturnId == cmd.ReturnId, ct))
        {
            return Result<ExchangeResponse>.Failure(Errors.Validation(
                "An exchange cannot be created before the return has been inspected."));
        }

        if (await ReturnHelpers.HasOutstandingRefundAsync(_refunds, cmd.ReturnId, ct))
        {
            return Result<ExchangeResponse>.Failure(Errors.Validation(
                "A return with a PENDING or APPROVED refund cannot be exchanged."));
        }

        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (!ReturnHelpers.LinesFullyAccounted(lines))
        {
            return Result<ExchangeResponse>.Failure(Errors.Validation(
                "Every line must be fully accounted (restocked + disposed = returned) " +
                "before the return can be exchanged."));
        }

        var storeId = ReturnHelpers.ReceivingStore(ret);
        if (storeId is null)
        {
            return Result<ExchangeResponse>.Failure(Errors.Validation(
                "This return has no receiving store recorded, so its outcome " +
                "cannot name the store Inventory must move stock in."));
        }

        var created = Domain.Exchange.Create(cmd.ReturnId, cmd.Request.NewSkuId,
            cmd.Request.Qty, cmd.Request.PriceDifference);
        if (created.IsFailure)
        {
            return Result<ExchangeResponse>.Failure(created.Error!);
        }

        var exchange = created.Value!;
        _exchanges.Add(exchange);

        var marked = ret.MarkExchanged();
        if (marked.IsFailure)
        {
            return Result<ExchangeResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnExchanged),
            new ReturnExchanged(_tenant.TenantId, ret.Id, exchange.Id, ret.SourceType,
                ret.SourceId, storeId.Value, exchange.NewSkuId, exchange.Qty,
                exchange.PriceDifference, ReturnHelpers.ToLineItems(lines),
                DateTimeOffset.UtcNow, ret.CustomerId, ret.CustomerPhone), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExchangeResponse>.Success(ExchangeResponse.From(exchange));
    }
}
