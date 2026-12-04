using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Deliveries;

/// <summary>
/// Marks an IN_TRANSIT delivery delivered and stamps the delivery time. The
/// delivery's fulfilment is marked delivered in the same transaction.
/// Emits <c>OrderDelivered</c> — the order itself stays DISPATCHED until the
/// operator marks it delivered with MarkOrderDelivered.
/// </summary>
public sealed record MarkDeliveryDeliveredCommand(Guid DeliveryId)
    : ICommand<DeliveryResponse>;

public sealed class MarkDeliveryDeliveredCommandValidator
    : AbstractValidator<MarkDeliveryDeliveredCommand>
{
    public MarkDeliveryDeliveredCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
    }
}

public sealed class MarkDeliveryDeliveredCommandHandler
    : IRequestHandler<MarkDeliveryDeliveredCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkDeliveryDeliveredCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _deliveries = deliveries;
        _fulfilments = fulfilments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<DeliveryResponse>> Handle(MarkDeliveryDeliveredCommand cmd,
        CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        }

        var moved = delivery.MarkDelivered();
        if (moved.IsFailure)
        {
            return Result<DeliveryResponse>.Failure(moved.Error!);
        }

        var fulfilment = await _fulfilments.GetByIdAsync(delivery.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        var fulfilmentDelivered = fulfilment.MarkDelivered();
        if (fulfilmentDelivered.IsFailure)
        {
            return Result<DeliveryResponse>.Failure(fulfilmentDelivered.Error!);
        }

        await _outbox.AddAsync("Delivery", delivery.Id, nameof(OrderDelivered),
            new OrderDelivered(_tenant.TenantId, fulfilment.OrderId, fulfilment.Id,
                delivery.Id, delivery.Courier, delivery.TrackingNumber,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
