using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Adds a line to a DRAFT order and re-derives the order total. The SKU is a
/// cross-service reference and is not validated; the price is the price as
/// agreed for this order (the charged price stands even if master prices
/// change later).
/// </summary>
public sealed record AddOrderLineCommand(Guid OrderId, AddOrderLineRequest Request)
    : ICommand<OrderLineResponse>;

public sealed class AddOrderLineCommandValidator : AbstractValidator<AddOrderLineCommand>
{
    public AddOrderLineCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.QtyOrdered).GreaterThan(0);
        RuleFor(x => x.Request.UnitPrice).GreaterThanOrEqualTo(0);
    }
}

public sealed class AddOrderLineCommandHandler
    : IRequestHandler<AddOrderLineCommand, Result<OrderLineResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public AddOrderLineCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<OrderLineResponse>> Handle(AddOrderLineCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderLineResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status != Domain.Order.Draft)
        {
            return Result<OrderLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT order (current status: {order.Status})."));
        }

        var created = Domain.OrderLine.Create(cmd.OrderId, cmd.Request.SkuId,
            cmd.Request.QtyOrdered, cmd.Request.UnitPrice, cmd.Request.TaxRatePercent,
            cmd.Request.HsnCode);
        if (created.IsFailure)
        {
            return Result<OrderLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);

        var all = await OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        // The new line is staged, not yet saved: the in-memory fake (and the
        // EF query) cannot be relied on to return it, so append it explicitly
        // — the same shape as POS's AddSaleLineCommand.
        all.Add(line);
        var recalculated = order.Recalculate(all);
        if (recalculated.IsFailure)
        {
            return Result<OrderLineResponse>.Failure(recalculated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderLineResponse>.Success(OrderLineResponse.From(line));
    }
}
