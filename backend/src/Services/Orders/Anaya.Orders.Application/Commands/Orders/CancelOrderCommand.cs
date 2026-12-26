using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Cancels a DRAFT, CONFIRMED or ALLOCATED order. Once picking has started,
/// a cancellation goes through Returns, not here. If the order had been
/// confirmed, the credit reserved against the B2B customer is released.
/// Emits <c>OrderCancelled</c> with the lines and whether the order had been
/// confirmed, so Inventory can release the reservation without a follow-up
/// read — and tell a draft cancel (no reservation ever created, release is
/// a no-op) from a confirmed cancel (a missing reservation is an error).
/// </summary>
public sealed record CancelOrderCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class CancelOrderCommandValidator : AbstractValidator<CancelOrderCommand>
{
    public CancelOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class CancelOrderCommandHandler
    : IRequestHandler<CancelOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CancelOrderCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IB2bCustomerRepository customers, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _orders = orders;
        _lines = lines;
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<OrderResponse>> Handle(CancelOrderCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status is not (Domain.Order.Draft or Domain.Order.Confirmed
            or Domain.Order.Allocated))
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                $"Only a DRAFT, CONFIRMED or ALLOCATED order can be cancelled " +
                $"(current status: {order.Status})."));
        }

        var wasConfirmed = order.Status != Domain.Order.Draft;

        // Release the credit reserved at confirmation, if any.
        if (wasConfirmed && order.B2bCustomerId.HasValue)
        {
            var customer = await _customers.GetByIdAsync(order.B2bCustomerId.Value, ct);
            if (customer is not null)
            {
                var released = customer.ReleaseCredit(order.TotalAmount);
                if (released.IsFailure)
                {
                    return Result<OrderResponse>.Failure(released.Error!);
                }
            }
        }

        var cancelled = order.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<OrderResponse>.Failure(cancelled.Error!);
        }

        var lines = await OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        await _outbox.AddAsync("Order", order.Id, nameof(OrderCancelled),
            new OrderCancelled(_tenant.TenantId, order.Id, order.OrderNumber,
                order.B2bCustomerId, wasConfirmed,
                lines.Select(l => new OrderLineItem(l.SkuId, l.QtyOrdered)).ToList(),
                DateTimeOffset.UtcNow, order.CustomerId, order.LoyaltyPointsRedeemed), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
