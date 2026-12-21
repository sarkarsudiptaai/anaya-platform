using Anaya.Orders.Application.Cqrs;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application;

/// <summary>
/// Storefront own-orders reads (C6/G5). Strict pin: Order.CustomerId must
/// equal the customer id from the validated customer JWT, inside the
/// tenant query filter (tenant pinned from the token). Another customer's
/// order is a 404, never a 403 leak. Line name is null: OrderLine carries
/// no name snapshot and Catalog is another service — the storefront joins
/// names from the catalog read path by skuId; a name is never invented.
/// Tracking events are derived from the timestamps that exist (order
/// created, fulfilment shipped, delivery delivered, last update) — there
/// is no order-event history table to replay.
/// </summary>
public sealed record StorefrontOrderSummary(
    Guid Id, string OrderNumber, string Status, decimal TotalAmount,
    DateTimeOffset PlacedAt, int ItemCount);

public sealed record StorefrontOrdersPage(
    IReadOnlyList<StorefrontOrderSummary> Items, int Page, int PageSize, long Total);

public sealed record StorefrontOrderLine(
    Guid SkuId, string? Name, decimal Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record StorefrontDeliverySummary(
    string? Status, string? SlotLabel, string? AddressSummary);

public sealed record StorefrontOrderDetail(
    Guid Id, string OrderNumber, string Status, decimal TotalAmount,
    DateTimeOffset PlacedAt, IReadOnlyList<StorefrontOrderLine> Lines,
    StorefrontDeliverySummary Delivery);

public sealed record StorefrontTrackingEvent(string Status, DateTimeOffset At, string? Note);

public sealed record StorefrontTrackingResponse(
    Guid OrderId, string Status, IReadOnlyList<StorefrontTrackingEvent> Events);

public sealed record ListStorefrontOrdersQuery(Guid CustomerId, int Page, int PageSize)
    : IQuery<StorefrontOrdersPage>;
public sealed record GetStorefrontOrderQuery(Guid CustomerId, Guid OrderId)
    : IQuery<StorefrontOrderDetail>;
public sealed record GetStorefrontOrderTrackingQuery(Guid CustomerId, Guid OrderId)
    : IQuery<StorefrontTrackingResponse>;

public sealed class ListStorefrontOrdersQueryHandler(IOrdersDbContext db)
    : IRequestHandler<ListStorefrontOrdersQuery, Result<StorefrontOrdersPage>>
{
    public async Task<Result<StorefrontOrdersPage>> Handle(
        ListStorefrontOrdersQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);
        var orders = db.Orders.AsNoTracking()
            .Where(o => o.CustomerId == query.CustomerId);
        var total = await orders.CountAsync(ct);
        var pageOrders = await orders
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var orderIds = pageOrders.Select(o => o.Id).ToList();
        var counts = await db.OrderLines.AsNoTracking()
            .Where(l => orderIds.Contains(l.OrderId))
            .GroupBy(l => l.OrderId)
            .Select(g => new { OrderId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.OrderId, g => g.Count, ct);
        var items = pageOrders.Select(o => new StorefrontOrderSummary(
            o.Id, o.OrderNumber, o.Status, o.TotalAmount, o.CreatedAt,
            counts.TryGetValue(o.Id, out var count) ? count : 0)).ToList();
        return Result<StorefrontOrdersPage>.Success(
            new StorefrontOrdersPage(items, page, pageSize, total));
    }
}

public sealed class GetStorefrontOrderQueryHandler(IOrdersDbContext db)
    : IRequestHandler<GetStorefrontOrderQuery, Result<StorefrontOrderDetail>>
{
    public async Task<Result<StorefrontOrderDetail>> Handle(
        GetStorefrontOrderQuery query, CancellationToken ct)
    {
        var order = await StorefrontOrderLookup.OwnOrderAsync(
            db, query.CustomerId, query.OrderId, ct);
        if (order is null)
        {
            return Result<StorefrontOrderDetail>.Failure(Errors.NotFound("Order"));
        }

        var lines = await db.OrderLines.AsNoTracking()
            .Where(l => l.OrderId == order.Id)
            .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .Select(l => new StorefrontOrderLine(
                l.SkuId, null, l.QtyOrdered, l.UnitPrice, l.LineTotal))
            .ToListAsync(ct);
        var delivery = await StorefrontOrderLookup.LatestDeliveryAsync(db, order.Id, ct);
        string? slotLabel = null;
        if (order.DeliverySlotId.HasValue)
        {
            var slot = await db.DeliverySlots.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == order.DeliverySlotId.Value, ct);
            if (slot is not null)
            {
                slotLabel = $"{slot.SlotDate:yyyy-MM-dd} {slot.StartTime:HH:mm}–{slot.EndTime:HH:mm}";
            }
        }

        var addressParts = new[] { order.DeliveryAddress, order.DeliveryCity, order.DeliveryPincode }
            .Where(part => !string.IsNullOrWhiteSpace(part));
        var addressSummary = string.Join(", ", addressParts);
        return Result<StorefrontOrderDetail>.Success(new StorefrontOrderDetail(
            order.Id, order.OrderNumber, order.Status, order.TotalAmount, order.CreatedAt,
            lines,
            new StorefrontDeliverySummary(
                delivery?.Status ?? order.Status, slotLabel,
                addressSummary.Length == 0 ? null : addressSummary)));
    }
}

public sealed class GetStorefrontOrderTrackingQueryHandler(IOrdersDbContext db)
    : IRequestHandler<GetStorefrontOrderTrackingQuery, Result<StorefrontTrackingResponse>>
{
    public async Task<Result<StorefrontTrackingResponse>> Handle(
        GetStorefrontOrderTrackingQuery query, CancellationToken ct)
    {
        var order = await StorefrontOrderLookup.OwnOrderAsync(
            db, query.CustomerId, query.OrderId, ct);
        if (order is null)
        {
            return Result<StorefrontTrackingResponse>.Failure(Errors.NotFound("Order"));
        }

        var events = new List<StorefrontTrackingEvent>
        {
            new("PLACED", order.CreatedAt, null),
        };
        var fulfilments = await db.Fulfilments.AsNoTracking()
            .Where(f => f.OrderId == order.Id).ToListAsync(ct);
        foreach (var fulfilment in fulfilments.Where(f => f.ShippedAt.HasValue))
        {
            events.Add(new StorefrontTrackingEvent(
                "DISPATCHED", fulfilment.ShippedAt!.Value, null));
        }

        var delivery = await StorefrontOrderLookup.LatestDeliveryAsync(db, order.Id, ct);
        if (delivery?.DeliveredAt is not null)
        {
            events.Add(new StorefrontTrackingEvent(
                "DELIVERED", delivery.DeliveredAt.Value, null));
        }

        if (order.UpdatedAt > order.CreatedAt
            && events.All(e => e.Status != order.Status))
        {
            events.Add(new StorefrontTrackingEvent(order.Status, order.UpdatedAt, null));
        }

        return Result<StorefrontTrackingResponse>.Success(new StorefrontTrackingResponse(
            order.Id, order.Status,
            events.OrderBy(e => e.At).ToList()));
    }
}

/// <summary>Own-data pin, kept as a pure function so it is unit-testable
/// without a database; the EF predicate below enforces the same rule in SQL.</summary>
public static class StorefrontOwnership
{
    public static bool IsOwn(Guid? ownerCustomerId, Guid customerId) =>
        ownerCustomerId.HasValue && ownerCustomerId.Value == customerId
        && customerId != Guid.Empty;
}

internal static class StorefrontOrderLookup
{
    public static async Task<Domain.Order?> OwnOrderAsync(
        IOrdersDbContext db, Guid customerId, Guid orderId, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(
            o => o.Id == orderId && o.CustomerId == customerId, ct);
        return order is not null && StorefrontOwnership.IsOwn(order.CustomerId, customerId)
            ? order
            : null;
    }

    public static async Task<Domain.Delivery?> LatestDeliveryAsync(
        IOrdersDbContext db, Guid orderId, CancellationToken ct)
    {
        var fulfilmentIds = await db.Fulfilments.AsNoTracking()
            .Where(f => f.OrderId == orderId).Select(f => f.Id).ToListAsync(ct);
        if (fulfilmentIds.Count == 0)
        {
            return null;
        }

        return await db.Deliveries.AsNoTracking()
            .Where(d => fulfilmentIds.Contains(d.FulfilmentId))
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .FirstOrDefaultAsync(ct);
    }
}
