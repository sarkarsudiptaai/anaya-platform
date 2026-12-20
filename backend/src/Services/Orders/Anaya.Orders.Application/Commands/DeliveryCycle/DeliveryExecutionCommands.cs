using System.Security.Cryptography;
using System.Text;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.DeliveryCycle;

// Slice 9 delivery execution (S-E7.3–S-E7.5, S-E7.11): rider assignment,
// out-for-delivery, POD OTP, failed delivery + reattempt, RTO.

public sealed record AssignRiderCommand(Guid DeliveryId, AssignRiderRequest Request)
    : ICommand<DeliveryResponse>;
public sealed class AssignRiderCommandValidator : AbstractValidator<AssignRiderCommand>
{
    public AssignRiderCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
        RuleFor(x => x.Request.RiderName).NotEmpty().MaximumLength(200);
    }
}
public sealed class AssignRiderCommandHandler
    : IRequestHandler<AssignRiderCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;
    public AssignRiderCommandHandler(IDeliveryRepository deliveries, IUnitOfWork uow)
    { _deliveries = deliveries; _uow = uow; }

    public async Task<Result<DeliveryResponse>> Handle(AssignRiderCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var assigned = delivery.AssignRider(cmd.Request.RiderId, cmd.Request.RiderName,
            cmd.Request.RiderPhone);
        if (assigned.IsFailure) return Result<DeliveryResponse>.Failure(assigned.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}

public sealed record MarkOutForDeliveryCommand(Guid DeliveryId) : ICommand<DeliveryResponse>;
public sealed class MarkOutForDeliveryCommandValidator : AbstractValidator<MarkOutForDeliveryCommand>
{
    public MarkOutForDeliveryCommandValidator() => RuleFor(x => x.DeliveryId).NotEmpty();
}
public sealed class MarkOutForDeliveryCommandHandler
    : IRequestHandler<MarkOutForDeliveryCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IOrderRepository _orders;
    private readonly INotificationLogRepository _notifications;
    private readonly INotificationGateway _gateway;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkOutForDeliveryCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IOrderRepository orders,
        INotificationLogRepository notifications, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant,
        INotificationGateway? gateway = null)
    {
        _deliveries = deliveries; _fulfilments = fulfilments; _orders = orders;
        _notifications = notifications; _uow = uow; _outbox = outbox; _tenant = tenant;
        _gateway = gateway ?? new PlaceholderNotificationGateway();
    }

    public async Task<Result<DeliveryResponse>> Handle(MarkOutForDeliveryCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var moved = delivery.MarkOutForDelivery();
        if (moved.IsFailure) return Result<DeliveryResponse>.Failure(moved.Error!);
        var fulfilment = await _fulfilments.GetByIdAsync(delivery.FulfilmentId, ct);
        if (fulfilment is not null)
        {
            var order = await _orders.GetByIdAsync(fulfilment.OrderId, ct);
            if (order is not null)
                _notifications.Add(NotificationIntents.ForOrder(order, "OUT_FOR_DELIVERY", _gateway));
            await _outbox.AddAsync("Delivery", delivery.Id, nameof(OrderDeliveryOutForDelivery),
                new OrderDeliveryOutForDelivery(_tenant.TenantId, delivery.Id,
                    fulfilment.OrderId, fulfilment.Id, delivery.RiderName,
                    delivery.AttemptCount, DateTimeOffset.UtcNow), ct);
        }
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}

/// <summary>
/// Issues a POD OTP: only the SHA-256 hash + expiry are stored; the code is
/// returned once to the caller for the (placeholder) notification channel
/// and never persisted or logged. Verification happens in the POD command.
/// </summary>
public sealed record IssuePodOtpCommand(Guid DeliveryId) : ICommand<PodOtpResponse>;
public sealed record PodOtpResponse(Guid DeliveryId, string Otp, DateTimeOffset ExpiresAt);
public sealed class IssuePodOtpCommandValidator : AbstractValidator<IssuePodOtpCommand>
{
    public IssuePodOtpCommandValidator() => RuleFor(x => x.DeliveryId).NotEmpty();
}
public sealed class IssuePodOtpCommandHandler
    : IRequestHandler<IssuePodOtpCommand, Result<PodOtpResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;
    public IssuePodOtpCommandHandler(IDeliveryRepository deliveries, IUnitOfWork uow)
    { _deliveries = deliveries; _uow = uow; }

    public static string Hash(string otp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(otp)));

    public async Task<Result<PodOtpResponse>> Handle(IssuePodOtpCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<PodOtpResponse>.Failure(Errors.NotFound("Delivery"));
        var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var expires = DateTimeOffset.UtcNow.AddHours(12);
        var issued = delivery.IssuePodOtp(Hash(otp), expires);
        if (issued.IsFailure) return Result<PodOtpResponse>.Failure(issued.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<PodOtpResponse>.Success(new PodOtpResponse(delivery.Id, otp, expires));
    }
}

/// <summary>Failed delivery with reason + reattempt scheduling (S-E7.4).</summary>
public sealed record FailDeliveryCommand(Guid DeliveryId, FailDeliveryRequest Request)
    : ICommand<DeliveryResponse>;
public sealed class FailDeliveryCommandValidator : AbstractValidator<FailDeliveryCommand>
{
    public FailDeliveryCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
        RuleFor(x => x.Request.Reason).NotEmpty().MaximumLength(500);
    }
}
public sealed class FailDeliveryCommandHandler
    : IRequestHandler<FailDeliveryCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    public FailDeliveryCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    { _deliveries = deliveries; _fulfilments = fulfilments; _uow = uow; _outbox = outbox; _tenant = tenant; }

    public async Task<Result<DeliveryResponse>> Handle(FailDeliveryCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var failed = delivery.MarkFailed(cmd.Request.Reason, cmd.Request.NextAttemptAt);
        if (failed.IsFailure) return Result<DeliveryResponse>.Failure(failed.Error!);
        var fulfilment = await _fulfilments.GetByIdAsync(delivery.FulfilmentId, ct);
        if (fulfilment is not null)
            await _outbox.AddAsync("Delivery", delivery.Id, nameof(OrderDeliveryFailed),
                new OrderDeliveryFailed(_tenant.TenantId, delivery.Id, fulfilment.OrderId,
                    cmd.Request.Reason, delivery.AttemptCount, cmd.Request.NextAttemptAt,
                    DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}

public sealed record InitiateRtoCommand(Guid DeliveryId, RtoRequest Request)
    : ICommand<DeliveryResponse>;
public sealed class InitiateRtoCommandValidator : AbstractValidator<InitiateRtoCommand>
{
    public InitiateRtoCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
        RuleFor(x => x.Request.Reason).NotEmpty();
    }
}
public sealed class InitiateRtoCommandHandler
    : IRequestHandler<InitiateRtoCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;
    public InitiateRtoCommandHandler(IDeliveryRepository deliveries, IUnitOfWork uow)
    { _deliveries = deliveries; _uow = uow; }

    public async Task<Result<DeliveryResponse>> Handle(InitiateRtoCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var initiated = delivery.InitiateRto(cmd.Request.Reason);
        if (initiated.IsFailure) return Result<DeliveryResponse>.Failure(initiated.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}

/// <summary>
/// RTO receipt at the fulfilling store (S-E7.4): emits the stock leg —
/// Inventory posts the returned goods IN + quarantine (condition check),
/// never straight back to available. Lines derive from the fulfilment
/// (minus anything already delivered on a partial).
/// </summary>
public sealed record ReceiveRtoCommand(Guid DeliveryId) : ICommand<DeliveryResponse>;
public sealed class ReceiveRtoCommandValidator : AbstractValidator<ReceiveRtoCommand>
{
    public ReceiveRtoCommandValidator() => RuleFor(x => x.DeliveryId).NotEmpty();
}
public sealed class ReceiveRtoCommandHandler
    : IRequestHandler<ReceiveRtoCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _fulfilmentLines;
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _orderLines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReceiveRtoCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IFulfilmentLineRepository fulfilmentLines,
        IOrderRepository orders, IOrderLineRepository orderLines, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _deliveries = deliveries; _fulfilments = fulfilments;
        _fulfilmentLines = fulfilmentLines; _orders = orders; _orderLines = orderLines;
        _uow = uow; _outbox = outbox; _tenant = tenant;
    }

    public async Task<Result<DeliveryResponse>> Handle(ReceiveRtoCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        var fulfilment = await _fulfilments.GetByIdAsync(delivery.FulfilmentId, ct);
        if (fulfilment is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Fulfilment"));
        var order = await _orders.GetByIdAsync(fulfilment.OrderId, ct);
        if (order is null) return Result<DeliveryResponse>.Failure(Errors.NotFound("Order"));
        if (!order.StoreId.HasValue)
            return Result<DeliveryResponse>.Failure(Errors.Validation(
                "RTO receipt needs the fulfilling store on the order; refusing to guess a store."));

        var lines = new List<OrderLineItem>();
        foreach (var fl in await Fulfilments.FulfilmentLinesHelper.ListAllAsync(
                     _fulfilmentLines, fulfilment.Id, ct))
        {
            var orderLine = await _orderLines.GetByIdAsync(fl.OrderLineId, ct);
            if (orderLine is null) continue;
            var returning = fl.Qty - orderLine.QtyDelivered;
            if (returning > 0) lines.Add(new OrderLineItem(orderLine.SkuId, returning));
        }

        var received = delivery.MarkRtoReceived();
        if (received.IsFailure) return Result<DeliveryResponse>.Failure(received.Error!);
        await _outbox.AddAsync("Delivery", delivery.Id, nameof(OrderDeliveryRtoReceived),
            new OrderDeliveryRtoReceived(_tenant.TenantId, delivery.Id, order.Id,
                order.StoreId.Value, lines, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
