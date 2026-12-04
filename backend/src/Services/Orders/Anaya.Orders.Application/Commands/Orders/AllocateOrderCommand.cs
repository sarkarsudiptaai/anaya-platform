using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Allocates a CONFIRMED order: every line's allocated quantity becomes its
/// ordered quantity (full allocation). The stock reservation itself is made
/// through Inventory's API — this command only records the allocation state.
/// No outbox event: allocation is internal until the fulfilment dispatches.
/// </summary>
public sealed record AllocateOrderCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class AllocateOrderCommandValidator : AbstractValidator<AllocateOrderCommand>
{
    public AllocateOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class AllocateOrderCommandHandler
    : IRequestHandler<AllocateOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public AllocateOrderCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(AllocateOrderCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status != Domain.Order.Confirmed)
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                $"Only a CONFIRMED order can be allocated (current status: {order.Status})."));
        }

        var lines = await OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        if (lines.Count == 0)
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                "An order cannot be allocated without at least one line."));
        }

        foreach (var line in lines)
        {
            var allocated = line.AllocateAll();
            if (allocated.IsFailure)
            {
                return Result<OrderResponse>.Failure(allocated.Error!);
            }
        }

        var moved = order.Allocate();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
