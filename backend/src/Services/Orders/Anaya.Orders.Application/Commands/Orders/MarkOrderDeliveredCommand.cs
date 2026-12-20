using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Marks a DISPATCHED order delivered. Idempotent when POD already marked it DELIVERED (Slice 9).</summary>
public sealed record MarkOrderDeliveredCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class MarkOrderDeliveredCommandValidator
    : AbstractValidator<MarkOrderDeliveredCommand>
{
    public MarkOrderDeliveredCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class MarkOrderDeliveredCommandHandler
    : IRequestHandler<MarkOrderDeliveredCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public MarkOrderDeliveredCommandHandler(IOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(MarkOrderDeliveredCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status == Domain.Order.Delivered)
        {
            return Result<OrderResponse>.Success(OrderResponse.From(order));
        }

        var moved = order.MarkDelivered();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
