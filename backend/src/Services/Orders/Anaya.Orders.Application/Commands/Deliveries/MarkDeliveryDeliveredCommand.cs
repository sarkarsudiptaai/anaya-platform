using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Application.Services;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Deliveries;

/// <summary>
/// Slice 9 (S-E7.3/S-E7.5): delivered requires POD evidence — recipient
/// plus verified OTP / signature ref / photo ref. Capturing actor from
/// JWT claims, never the body. Offline POD replays by idempotency key.
/// Partial lines derive PARTIALLY_DELIVERED, pro-rata refund (S-E7.10),
/// refused/damaged stock leg event for Inventory (IN + quarantine).
/// </summary>
public sealed record MarkDeliveryDeliveredCommand(Guid DeliveryId, PodRequest? Pod = null)
    : ICommand<DeliveryResponse>;

public sealed class MarkDeliveryDeliveredCommandValidator
    : AbstractValidator<MarkDeliveryDeliveredCommand>
{
    public MarkDeliveryDeliveredCommandValidator() => RuleFor(x => x.DeliveryId).NotEmpty();
}

public sealed class MarkDeliveryDeliveredCommandHandler
    : IRequestHandler<MarkDeliveryDeliveredCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IOrderRepository? _orders;
    private readonly IOrderLineRepository? _orderLines;
    private readonly IFulfilmentLineRepository? _fulfilmentLines;
    private readonly IDeliveryLineRepository? _deliveryLines;
    private readonly IOrderInvoiceRepository? _invoices;
    private readonly INotificationLogRepository? _notifications;
    private readonly IActorProvider? _actor;
    private readonly INotificationGateway _gateway;

    public MarkDeliveryDeliveredCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant,
        IOrderRepository? orders = null, IOrderLineRepository? orderLines = null,
        IFulfilmentLineRepository? fulfilmentLines = null,
        IDeliveryLineRepository? deliveryLines = null,
        IOrderInvoiceRepository? invoices = null,
        INotificationLogRepository? notifications = null,
        IActorProvider? actor = null, INotificationGateway? gateway = null)
    {
        _deliveries = deliveries; _fulfilments = fulfilments; _uow = uow;
        _outbox = outbox; _tenant = tenant; _orders = orders;
        _orderLines = orderLines; _fulfilmentLines = fulfilmentLines;
        _deliveryLines = deliveryLines; _invoices = invoices;
        _notifications = notifications; _actor = actor;
        _gateway = gateway ?? new PlaceholderNotificationGateway();
    }

    public async Task<Result<DeliveryResponse>> Handle(MarkDeliveryDeliveredCommand cmd,
        CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null)
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var pod = cmd.Pod;
        if (pod?.IdempotencyKey is not null
            && delivery.PodIdempotencyKey == pod.IdempotencyKey
            && delivery.Status is Domain.Delivery.Delivered
                or Domain.Delivery.PartiallyDelivered)
            return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));

        var fulfilment = await _fulfilments.GetByIdAsync(delivery.FulfilmentId, ct);
        if (fulfilment is null)
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Fulfilment"));

        var otpVerified = false;
        if (!string.IsNullOrWhiteSpace(pod?.Otp))
        {
            if (delivery.PodOtpHash is null || delivery.PodOtpExpiresAt is null
                || delivery.PodOtpExpiresAt < DateTimeOffset.UtcNow
                || delivery.PodOtpHash != IssuePodOtpCommandHandler.Hash(pod.Otp.Trim()))
                return Result<DeliveryResponse>.Failure(Errors.Validation(
                    "POD OTP is invalid or expired."));
            otpVerified = true;
        }

        Domain.Order? order = _orders is null
            ? null : await _orders.GetByIdAsync(fulfilment.OrderId, ct);
        var partial = false;
        var refund = 0m;
        var deliveredValue = 0m;
        var refusedLines = new List<OrderLineItem>();
        var outcomes = new List<(Domain.OrderLine Line, DeliveryLineRequest Req, decimal Dispatched)>();

        if (pod?.Lines is { Count: > 0 })
        {
            if (_orderLines is null || _fulfilmentLines is null || _deliveryLines is null)
                return Result<DeliveryResponse>.Failure(Errors.Validation(
                    "Partial delivery lines are not available in this host configuration."));
            var dispatchedByLine = (await Fulfilments.FulfilmentLinesHelper.ListAllAsync(
                    _fulfilmentLines, fulfilment.Id, ct))
                .GroupBy(l => l.OrderLineId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
            foreach (var req in pod.Lines)
            {
                var line = await _orderLines.GetByIdAsync(req.OrderLineId, ct);
                if (line is null || line.OrderId != fulfilment.OrderId)
                    return Result<DeliveryResponse>.Failure(Errors.NotFound("OrderLine"));
                if (!dispatchedByLine.TryGetValue(req.OrderLineId, out var dispatched))
                    return Result<DeliveryResponse>.Failure(Errors.Validation(
                        $"Order line {req.OrderLineId} was not dispatched on this fulfilment."));
                if (req.QtyDelivered + req.QtyRefused + req.QtyDamaged > dispatched)
                    return Result<DeliveryResponse>.Failure(Errors.Validation(
                        "Delivered + refused + damaged exceeds dispatched qty for a line."));
                outcomes.Add((line, req, dispatched));
                deliveredValue += req.QtyDelivered * line.UnitPrice;
                refund += (req.QtyRefused + req.QtyDamaged) * line.UnitPrice;
                if (req.QtyRefused + req.QtyDamaged > 0)
                    refusedLines.Add(new OrderLineItem(line.SkuId,
                        req.QtyRefused + req.QtyDamaged));
                if (req.QtyDelivered < dispatched) partial = true;
            }
            if (order is not null && refund > 0)
            {
                var goods = order.TotalAmount - order.DeliveryCharge - order.CodFee;
                if (goods > 0)
                    refund += decimal.Round(order.DeliveryCharge * refund / goods, 2);
            }
            if (refusedLines.Count > 0 && order?.StoreId is null)
                return Result<DeliveryResponse>.Failure(Errors.Validation(
                    "Refused/damaged stock leg needs the fulfilling store; refusing to guess."));
        }

        var moved = delivery.MarkDelivered(pod?.RecipientName, otpVerified,
            pod?.SignatureRef, pod?.PhotoRef, pod?.Latitude, pod?.Longitude,
            pod?.CapturedAt, _actor?.ActorId, pod?.IdempotencyKey, partial);
        if (moved.IsFailure)
            return Result<DeliveryResponse>.Failure(moved.Error!);

        foreach (var (line, req, dispatched) in outcomes)
        {
            var recorded = line.RecordDeliveryOutcome(req.QtyDelivered, req.QtyRefused,
                req.QtyDamaged);
            if (recorded.IsFailure)
                return Result<DeliveryResponse>.Failure(recorded.Error!);
            var created = Domain.DeliveryLine.Create(delivery.Id, line.Id, line.SkuId,
                dispatched, req.QtyDelivered, req.QtyRefused, req.QtyDamaged, req.Note);
            if (created.IsFailure)
                return Result<DeliveryResponse>.Failure(created.Error!);
            _deliveryLines!.Add(created.Value!);
        }

        if (partial)
        {
            var fp = fulfilment.MarkPartiallyDelivered();
            if (fp.IsFailure) return Result<DeliveryResponse>.Failure(fp.Error!);
            if (order is not null && order.Status == Domain.Order.Dispatched)
            {
                var op = order.MarkPartiallyDelivered();
                if (op.IsFailure) return Result<DeliveryResponse>.Failure(op.Error!);
            }
            if (_invoices is not null && refund > 0)
            {
                var invoices = await _invoices.ListAsync(
                    i => i.OrderId == fulfilment.OrderId
                        && i.Status != Domain.OrderInvoice.Cancelled,
                    new PaginationParams(1, 1), ct);
                if (invoices.Items.Count > 0)
                {
                    var refunded = invoices.Items[0].RecordRefund(refund);
                    if (refunded.IsFailure)
                        return Result<DeliveryResponse>.Failure(refunded.Error!);
                }
            }
            await _outbox.AddAsync("Delivery", delivery.Id,
                nameof(OrderDeliveryPartiallyDelivered),
                new OrderDeliveryPartiallyDelivered(_tenant.TenantId, delivery.Id,
                    fulfilment.OrderId, deliveredValue, refund, refusedLines,
                    order?.StoreId ?? Guid.Empty, DateTimeOffset.UtcNow), ct);
        }
        else
        {
            var fulfilmentDelivered = fulfilment.MarkDelivered();
            if (fulfilmentDelivered.IsFailure)
                return Result<DeliveryResponse>.Failure(fulfilmentDelivered.Error!);
            if (order is not null && order.Status is Domain.Order.Dispatched
                or Domain.Order.PartiallyDelivered)
            {
                var od = order.MarkDelivered();
                if (od.IsFailure) return Result<DeliveryResponse>.Failure(od.Error!);
            }
            await _outbox.AddAsync("Delivery", delivery.Id, nameof(OrderDelivered),
                new OrderDelivered(_tenant.TenantId, fulfilment.OrderId, fulfilment.Id,
                    delivery.Id, delivery.Courier, delivery.TrackingNumber,
                    DateTimeOffset.UtcNow), ct);
        }

        if (order is not null && _notifications is not null)
            _notifications.Add(NotificationIntents.ForOrder(order,
                partial ? "PARTIALLY_DELIVERED" : "DELIVERED", _gateway));

        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
