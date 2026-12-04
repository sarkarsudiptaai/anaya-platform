using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Marks a PICKED order packed.</summary>
public sealed record MarkOrderPackedCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class MarkOrderPackedCommandValidator : AbstractValidator<MarkOrderPackedCommand>
{
    public MarkOrderPackedCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class MarkOrderPackedCommandHandler
    : IRequestHandler<MarkOrderPackedCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public MarkOrderPackedCommandHandler(IOrderRepository orders, IUnitOfWork uow)
    {
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(MarkOrderPackedCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        var moved = order.MarkPacked();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
