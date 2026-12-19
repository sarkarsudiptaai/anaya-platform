using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L4 — consumer of OrderCancelled: releases the order's ACTIVE B2B
/// reservations, lifting each remaining hold (a partially dispatched order
/// releases only what has not shipped) and emitting
/// <c>InventoryReservationReleased</c> per reservation with the quantity
/// released. The store is recovered from each reservation row — the event
/// carries none.
///
/// The WasConfirmed flag (integration pass §5 L4, adopted 2026-12-19) is
/// what makes this safe: a draft cancel was never confirmed, so no
/// reservation exists and the leg is a success no-op (the inbox row is
/// still recorded). A confirmed cancel MUST find ACTIVE reservations —
/// finding none means L3 has not run or failed, so the handler fails and
/// the worker nacks/requeues instead of silently stranding the hold.
///
/// Idempotent via inbox_events (event id OrderCancelled:{OrderId}). Tenant
/// comes from the event; the lookup filters on it explicitly as well as
/// through the worker's tenant override. Everything is validated before
/// any hold lifts, and inbox row, reservations, balances and outbox rows
/// commit in one SaveChanges.
/// </summary>
public sealed class OrderCancelledHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public OrderCancelledHandler(IInboxStore inbox,
        IStockReservationRepository reservations, IStockBalanceRepository balances,
        IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _reservations = reservations;
        _balances = balances;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(OrderCancelled evt, CancellationToken ct = default)
    {
        var eventId = $"OrderCancelled:{evt.OrderId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (!evt.WasConfirmed)
        {
            // Draft cancel: L3 never ran, no reservation exists to release.
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }

        var page = await _reservations.ListAsync(
            r => r.TenantId == evt.TenantId
                && r.SourceType == StockReservation.B2B
                && r.SourceId == evt.OrderId
                && r.Status == StockReservation.Active,
            new PaginationParams(1, 100), ct);
        var active = page.Items.ToList();
        if (active.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"OrderCancelled {evt.OrderNumber} was confirmed but no ACTIVE B2B " +
                "reservation exists for it; the confirm leg (L3) has not landed yet."));
        }

        // Resolve every balance before lifting any hold.
        var plan = new List<(StockReservation Reservation, StockBalance Balance, decimal Remaining)>();
        foreach (var reservation in active)
        {
            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, reservation.SkuId, reservation.StoreId, ct);
            if (balance is null)
            {
                return Result.Failure(Errors.NotFound("StockBalance"));
            }

            plan.Add((reservation, balance, reservation.RemainingQty));
        }

        foreach (var (reservation, balance, remaining) in plan)
        {
            var released = reservation.Release();
            if (released.IsFailure)
            {
                return Result.Failure(released.Error!);
            }

            var lifted = balance.ReleaseReserved(remaining);
            if (lifted.IsFailure)
            {
                return Result.Failure(lifted.Error!);
            }

            await _outbox.AddAsync("StockReservation", reservation.Id,
                nameof(InventoryReservationReleased),
                new InventoryReservationReleased(evt.TenantId, reservation.Id,
                    reservation.SkuId, reservation.StoreId, remaining,
                    DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
