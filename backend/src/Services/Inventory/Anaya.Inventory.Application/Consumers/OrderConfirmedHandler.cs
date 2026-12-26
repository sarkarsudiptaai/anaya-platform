using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L3 — consumer of OrderConfirmed: creates one B2B reservation per SKU
/// (duplicate SKUs in the lines are aggregated), SourceType B2B, SourceId
/// the order id, against the fulfilling store the event carries — Orders
/// refuses to confirm without one (integration pass §4(a), adopted
/// 2026-12-19), so the store is never guessed. Each hold moves the
/// balance's reserved bucket and emits <c>InventoryReservationCreated</c>.
///
/// Idempotent via inbox_events (event id OrderConfirmed:{OrderId}): a
/// redelivery is a no-op. Tenant comes from the event and is stamped on
/// every reservation row explicitly (the worker also sets the tenant
/// override, so the outbox rows carry it too). Availability for every SKU
/// is checked before any hold is taken: insufficient stock fails the whole
/// event with nothing mutated, and the worker nacks/requeues — the order
/// stays confirmed in Orders, so the reservation is owed, never silently
/// dropped. Inbox row, reservations, balances and outbox rows commit in
/// one SaveChanges.
/// </summary>
public sealed class OrderConfirmedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockReservationRepository _reservations;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public OrderConfirmedHandler(IInboxStore inbox,
        IStockReservationRepository reservations, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _reservations = reservations;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(OrderConfirmed evt, CancellationToken ct = default)
    {
        var eventId = $"OrderConfirmed:{evt.OrderId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        // Slice A: storefront checkout may already hold stock via the
        // synchronous reserve API (same SourceId = order id). If active
        // holds cover the event lines, this leg is already done.
        var existingHolds = await _reservations.ListAsync(
            r => r.TenantId == evt.TenantId
                && r.SourceType == StockReservation.B2B
                && r.SourceId == evt.OrderId
                && r.Status == StockReservation.Active,
            new PaginationParams(1, 100), ct);
        if (existingHolds.Items.Count > 0)
        {
            await _uow.SaveChangesAsync(ct); // inbox row only
            return Result.Success();
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"OrderConfirmed {evt.OrderNumber} carries no fulfilling StoreId; " +
                "cannot reserve stock."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.Qty),
                AnyNonPositive: g.Any(l => l.Qty <= 0)))
            .ToList();

        // Resolve and check every balance before taking any hold.
        var plan = new List<(Guid SkuId, decimal Qty, StockBalance Balance)>();
        foreach (var line in lines)
        {
            if (line.AnyNonPositive || line.Qty <= 0)
            {
                return Result.Failure(Errors.Validation(
                    $"OrderConfirmed {evt.OrderNumber} line for SKU {line.SkuId} has a " +
                    "non-positive quantity."));
            }

            var balance = await _posting.GetOrCreateBalanceAsync(
                line.SkuId, evt.StoreId, ct, evt.TenantId);
            if (balance.IsFailure)
            {
                return Result.Failure(balance.Error!);
            }

            if (line.Qty > balance.Value!.Available())
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot reserve {line.Qty} of SKU {line.SkuId} for order " +
                    $"{evt.OrderNumber}: only {balance.Value.Available()} is available " +
                    $"at store {evt.StoreId}."));
            }

            plan.Add((line.SkuId, line.Qty, balance.Value));
        }

        foreach (var (skuId, qty, balance) in plan)
        {
            var created = StockReservation.Create(skuId, evt.StoreId,
                StockReservation.B2B, evt.OrderId, qty, null);
            if (created.IsFailure)
            {
                return Result.Failure(created.Error!);
            }

            var reserved = balance.Reserve(qty);
            if (reserved.IsFailure)
            {
                return Result.Failure(reserved.Error!);
            }

            var reservation = created.Value!;
            reservation.TenantId = evt.TenantId;
            _reservations.Add(reservation);

            await _outbox.AddAsync("StockReservation", reservation.Id,
                nameof(InventoryReservationCreated),
                new InventoryReservationCreated(evt.TenantId, reservation.Id, skuId,
                    evt.StoreId, StockReservation.B2B, evt.OrderId, qty,
                    DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
