using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Marks a PACKED order dispatched.</summary>
public sealed record MarkOrderDispatchedCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class MarkOrderDispatchedCommandValidator
    : AbstractValidator<MarkOrderDispatchedCommand>
{
    public MarkOrderDispatchedCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class MarkOrderDispatchedCommandHandler
    : IRequestHandler<MarkOrderDispatchedCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public MarkOrderDispatchedCommandHandler(IOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(MarkOrderDispatchedCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        var moved = order.MarkDispatched();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
