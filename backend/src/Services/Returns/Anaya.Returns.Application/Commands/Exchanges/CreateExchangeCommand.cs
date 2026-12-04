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
/// with at least one inspection recorded, and no refund may be outstanding (a
/// return with money in flight cannot take the exchange outcome). The price
/// difference is positive when the customer pays extra and negative when the
/// customer is owed money. Emits <c>ReturnExchanged</c>, so Inventory can post
/// the replacement item out and Finance can settle the difference.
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
    private readonly IInspectionRepository _inspections;
    private readonly IRefundRepository _refunds;
    private readonly IExchangeRepository _exchanges;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateExchangeCommandHandler(IReturnRepository returns,
        IInspectionRepository inspections, IRefundRepository refunds,
        IExchangeRepository exchanges, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _returns = returns;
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
                ret.SourceId, ret.StoreId, exchange.NewSkuId, exchange.Qty,
                exchange.PriceDifference, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExchangeResponse>.Success(ExchangeResponse.From(exchange));
    }
}
