using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L5 — consumer of OrderFulfilmentDispatched: consumes the dispatched
/// quantity against the order's ACTIVE B2B reservation per SKU, partially
/// when the fulfilment splits an order line (integration pass §5 L5 option
/// (i), adopted 2026-12-19). The reservation stays ACTIVE until its
/// remaining quantity reaches zero. Per quantity consumed: the balance's
/// reserved bucket and physical stock both drop, one ledger OUT row is
/// written (document type B2B, document id the order id — the same shape
/// ConsumeReservationCommand writes, and the ONLY ledger row: this handler
/// must not also PostOutAsync or the dispatch would double-count), and
/// <c>InventoryReservationConsumed</c> is emitted with the consumed
/// quantity. If several ACTIVE reservations exist for one SKU they are
/// consumed oldest first.
///
/// A dispatched SKU with no ACTIVE reservation (or less remaining than
/// dispatched) is an error, never a skip: L3 has not landed or the order
/// was over-dispatched, so the handler fails and the worker nacks/requeues.
/// Idempotent via inbox_events (event id
/// OrderFulfilmentDispatched:{FulfilmentId}) — each split fulfilment has
/// its own id, so partial dispatches each land exactly once. Tenant comes
/// from the event; the store is recovered from each reservation row.
/// Everything is validated before any consumption, and inbox row,
/// reservations, balances, ledger and outbox rows commit in one
/// SaveChanges.
/// </summary>
public sealed class OrderFulfilmentDispatchedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public OrderFulfilmentDispatchedHandler(IInboxStore inbox,
        IStockReservationRepository reservations, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _reservations = reservations;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(OrderFulfilmentDispatched evt,
        CancellationToken ct = default)
    {
        var eventId = $"OrderFulfilmentDispatched:{evt.FulfilmentId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.Qty),
                AnyNonPositive: g.Any(l => l.Qty <= 0)))
            .ToList();

        // Plan every consumption before applying any: reservation(s),
        // balance and quantity per slice.
        var plan = new List<(StockReservation Reservation, StockBalance Balance, decimal Qty)>();
        foreach (var line in lines)
        {
            if (line.AnyNonPositive || line.Qty <= 0)
            {
                return Result.Failure(Errors.Validation(
                    $"OrderFulfilmentDispatched for order {evt.OrderId} line for SKU " +
                    $"{line.SkuId} has a non-positive quantity."));
            }

            var page = await _reservations.ListAsync(
                r => r.TenantId == evt.TenantId
                    && r.SourceType == StockReservation.B2B
                    && r.SourceId == evt.OrderId
                    && r.SkuId == line.SkuId
                    && r.Status == StockReservation.Active,
                new PaginationParams(1, 100), ct);
            var active = page.Items.ToList();
            var remainingTotal = active.Sum(r => r.RemainingQty);
            if (active.Count == 0 || remainingTotal < line.Qty)
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot consume {line.Qty} of SKU {line.SkuId} for order " +
                    $"{evt.OrderId}: only {remainingTotal} remains reserved " +
                    "(the confirm leg L3 may not have landed yet)."));
            }

            var outstanding = line.Qty;
            foreach (var reservation in active)
            {
                if (outstanding == 0)
                {
                    break;
                }

                var balance = await _balances.GetBySkuStoreForTenantAsync(
                    evt.TenantId, reservation.SkuId, reservation.StoreId, ct);
                if (balance is null)
                {
                    return Result.Failure(Errors.NotFound("StockBalance"));
                }

                var slice = Math.Min(outstanding, reservation.RemainingQty);
                plan.Add((reservation, balance, slice));
                outstanding -= slice;
            }
        }

        foreach (var (reservation, balance, qty) in plan)
        {
            var consumed = reservation.ConsumePartial(qty);
            if (consumed.IsFailure)
            {
                return Result.Failure(consumed.Error!);
            }

            var taken = balance.ConsumeReserved(qty);
            if (taken.IsFailure)
            {
                return Result.Failure(taken.Error!);
            }

            // The balance move already happened above; this only writes the
            // audit row. Tenant stamped from the event explicitly.
            var outRow = await _posting.PostLedgerOnlyAsync(reservation.SkuId,
                reservation.StoreId, StockReservation.B2B, evt.OrderId, null,
                InventoryLedger.Out, qty, null, null, null, evt.TenantId);
            if (outRow.IsFailure)
            {
                return Result.Failure(outRow.Error!);
            }

            await _outbox.AddAsync("StockReservation", reservation.Id,
                nameof(InventoryReservationConsumed),
                new InventoryReservationConsumed(evt.TenantId, reservation.Id,
                    reservation.SkuId, reservation.StoreId, StockReservation.B2B,
                    evt.OrderId, qty, DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
