using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Marks an ALLOCATED order picked.</summary>
public sealed record MarkOrderPickedCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class MarkOrderPickedCommandValidator : AbstractValidator<MarkOrderPickedCommand>
{
    public MarkOrderPickedCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class MarkOrderPickedCommandHandler
    : IRequestHandler<MarkOrderPickedCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public MarkOrderPickedCommandHandler(IOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(MarkOrderPickedCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        var moved = order.MarkPicked();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
