using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of the three order lifecycle events: feeds the fulfilment
/// core. K49 records ordersConfirmed / ordersDispatched / ordersDelivered
/// counts per day (RECORDED — OTIF % and Cancellation % stay null:
/// promise dates are not in the events, and OrderCancelled is not a
/// first-build consumer event). The counts share one key (no channel
/// dimension — the dispatch and delivery events carry no channel, and
/// the confirmed event's channel id would make the three counts
/// incomparable across keys). Idempotent via inbox_events: the event id
/// is the order, fulfilment or delivery id respectively.
/// </summary>
public sealed class OrdersHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public OrdersHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public Task<Result> HandleAsync(OrderConfirmed evt, CancellationToken ct = default) =>
        CountAsync(evt.TenantId, "ordersConfirmed",
            $"OrderConfirmed:{evt.OrderId}", evt.OccurredAt, ct);

    public Task<Result> HandleAsync(OrderFulfilmentDispatched evt, CancellationToken ct = default) =>
        CountAsync(evt.TenantId, "ordersDispatched",
            $"OrderFulfilmentDispatched:{evt.FulfilmentId}", evt.OccurredAt, ct);

    public Task<Result> HandleAsync(OrderDelivered evt, CancellationToken ct = default) =>
        CountAsync(evt.TenantId, "ordersDelivered",
            $"OrderDelivered:{evt.DeliveryId}", evt.OccurredAt, ct);

    private async Task<Result> CountAsync(Guid tenantId, string component, string eventId,
        DateTimeOffset occurredAt, CancellationToken ct)
    {
        if (!await _inbox.TryRecordAsync(eventId, tenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(occurredAt);
        var counted = await _updater.AddDeltaAsync(tenantId, "K49", day,
            KpiDimensions.Empty,
            new Dictionary<string, decimal> { [component] = 1m },
            eventId, ct, KpiValue.Recorded);
        if (counted.IsFailure)
        {
            return Result.Failure(counted.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
