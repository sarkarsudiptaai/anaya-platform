using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Closes a DELIVERED order.</summary>
public sealed record CloseOrderCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class CloseOrderCommandValidator : AbstractValidator<CloseOrderCommand>
{
    public CloseOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class CloseOrderCommandHandler
    : IRequestHandler<CloseOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CloseOrderCommandHandler(IOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(CloseOrderCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        var moved = order.Close();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
