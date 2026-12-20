using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Confirms a DRAFT order. The fulfilling store must be decided by confirm
/// time (integration pass §4(a)): an order with no StoreId cannot confirm,
/// because Inventory reserves against that store and must never guess one.
/// For a B2B order the credit gate runs first: the
/// customer must be ACTIVE and the latest credit check for this order must be
/// APPROVED — a BLOCKED result (or no check at all) holds the order. On
/// confirmation the order total is reserved against the customer's credit
/// limit. Emits <c>OrderConfirmed</c> with the lines, so Inventory can
/// reserve the stock without a follow-up read (the same shape as
/// PosSaleCompleted).
/// </summary>
public sealed record ConfirmOrderCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class ConfirmOrderCommandValidator : AbstractValidator<ConfirmOrderCommand>
{
    public ConfirmOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class ConfirmOrderCommandHandler
    : IRequestHandler<ConfirmOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IB2bCustomerRepository _customers;
    private readonly ICreditCheckRepository _checks;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IDeliverySlotRepository? _slots;

    public ConfirmOrderCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IB2bCustomerRepository customers, ICreditCheckRepository checks, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant, IDeliverySlotRepository? slots = null)
    {
        _orders = orders;
        _lines = lines;
        _customers = customers;
        _checks = checks;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _slots = slots;
    }

    public async Task<Result<OrderResponse>> Handle(ConfirmOrderCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status != Domain.Order.Draft)
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                $"Only a DRAFT order can be confirmed (current status: {order.Status})."));
        }

        if (!order.StoreId.HasValue || order.StoreId.Value == Guid.Empty)
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                "Order cannot be confirmed: fulfilling store required — set StoreId " +
                "on the order so Inventory can reserve stock at that store."));
        }

        if (order.B2bCustomerId.HasValue)
        {
            var customer = await _customers.GetByIdAsync(order.B2bCustomerId.Value, ct);
            if (customer is null)
            {
                return Result<OrderResponse>.Failure(Errors.NotFound("B2bCustomer"));
            }

            if (customer.Status == Domain.B2bCustomer.Blocked)
            {
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "Order cannot be confirmed: the B2B customer is credit-blocked."));
            }

            var checks = await _checks.ListAsync(c => c.OrderId == cmd.OrderId,
                new PaginationParams(1, 100), ct);
            var latest = checks.Items
                .OrderByDescending(c => c.CheckedAt)
                .ThenByDescending(c => c.Id)
                .FirstOrDefault();
            if (latest is null)
            {
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "Order cannot be confirmed: no credit check has been run for it."));
            }

            if (latest.Result != Domain.CreditCheck.Approved)
            {
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "Order cannot be confirmed: the latest credit check is BLOCKED."));
            }

            var reserved = customer.ReserveCredit(order.TotalAmount);
            if (reserved.IsFailure)
            {
                return Result<OrderResponse>.Failure(reserved.Error!);
            }
        }

        // Slice 9 (S-E7.1): home delivery confirms only with address/slot/
        // source recorded, and the slot capacity is booked at confirm.
        if (order.FulfilmentType == Domain.Order.HomeDelivery)
        {
            if (order.DeliverySlotId is null || string.IsNullOrWhiteSpace(order.DeliveryPincode)
                || string.IsNullOrWhiteSpace(order.DeliveryAddress))
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "Home-delivery order cannot confirm without address, pincode and slot."));
            if (_slots is not null)
            {
                var slot = await _slots.GetByIdAsync(order.DeliverySlotId.Value, ct);
                if (slot is null)
                    return Result<OrderResponse>.Failure(Errors.Validation(
                        "Delivery slot not found."));
                var booked = slot.Book();
                if (booked.IsFailure)
                    return Result<OrderResponse>.Failure(booked.Error!);
            }
        }

        var confirmed = order.Confirm();
        if (confirmed.IsFailure)
        {
            return Result<OrderResponse>.Failure(confirmed.Error!);
        }

        var lines = await OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        await _outbox.AddAsync("Order", order.Id, nameof(OrderConfirmed),
            new OrderConfirmed(_tenant.TenantId, order.Id, order.OrderNumber,
                order.ChannelId, order.StoreId.Value, order.B2bCustomerId, order.TotalAmount,
                lines.Select(l => new OrderLineItem(l.SkuId, l.QtyOrdered)).ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
