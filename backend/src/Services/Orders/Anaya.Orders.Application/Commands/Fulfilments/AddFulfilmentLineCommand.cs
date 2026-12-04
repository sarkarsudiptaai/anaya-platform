using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>
/// Adds a line to a DRAFT fulfilment: how much of one order line this
/// fulfilment covers. The order line must belong to the fulfilment's order.
/// Over-fulfilment is guarded at dispatch, not here — several fulfilments
/// may split one order line between them.
/// </summary>
public sealed record AddFulfilmentLineCommand(Guid FulfilmentId,
    AddFulfilmentLineRequest Request) : ICommand<FulfilmentLineResponse>;

public sealed class AddFulfilmentLineCommandValidator
    : AbstractValidator<AddFulfilmentLineCommand>
{
    public AddFulfilmentLineCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
        RuleFor(x => x.Request.OrderLineId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class AddFulfilmentLineCommandHandler
    : IRequestHandler<AddFulfilmentLineCommand, Result<FulfilmentLineResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;
    private readonly IOrderLineRepository _orderLines;
    private readonly IUnitOfWork _uow;

    public AddFulfilmentLineCommandHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines, IOrderLineRepository orderLines, IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _lines = lines;
        _orderLines = orderLines;
        _uow = uow;
    }

    public async Task<Result<FulfilmentLineResponse>> Handle(AddFulfilmentLineCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentLineResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        if (fulfilment.Status != Domain.Fulfilment.Draft)
        {
            return Result<FulfilmentLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT fulfilment (current status: {fulfilment.Status})."));
        }

        var orderLine = await _orderLines.GetByIdAsync(cmd.Request.OrderLineId, ct);
        if (orderLine is null || orderLine.OrderId != fulfilment.OrderId)
        {
            return Result<FulfilmentLineResponse>.Failure(Errors.NotFound("OrderLine"));
        }

        var created = Domain.FulfilmentLine.Create(cmd.FulfilmentId,
            cmd.Request.OrderLineId, cmd.Request.Qty);
        if (created.IsFailure)
        {
            return Result<FulfilmentLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentLineResponse>.Success(FulfilmentLineResponse.From(line));
    }
}
