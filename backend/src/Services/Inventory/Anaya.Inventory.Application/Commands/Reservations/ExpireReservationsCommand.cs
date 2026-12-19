using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Reservations;

/// <summary>
/// Sweep: expires every ACTIVE reservation whose hold has run out, lifting the
/// hold on each and emitting <c>InventoryReservationReleased</c> per
/// reservation. Returns the number of reservations expired. Run on a schedule
/// (or manually) — reservations never expire on their own.
/// </summary>
public sealed record ExpireReservationsCommand : ICommand<int>;

public sealed class ExpireReservationsCommandHandler : IRequestHandler<ExpireReservationsCommand, Result<int>>
{
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ExpireReservationsCommandHandler(IStockReservationRepository reservations,
        IStockBalanceRepository balances, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _reservations = reservations;
        _balances = balances;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<int>> Handle(ExpireReservationsCommand cmd, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var due = await _reservations.ListAsync(r => r.Status == Domain.StockReservation.Active
                && r.ExpiresAt != null && r.ExpiresAt <= now,
            new PaginationParams(1, 100), ct);

        var expired = 0;
        foreach (var reservation in due.Items)
        {
            var expiredState = reservation.Expire();
            if (expiredState.IsFailure)
            {
                continue;
            }

            var balance = await _balances.GetBySkuStoreAsync(reservation.SkuId, reservation.StoreId, ct);
            if (balance is null)
            {
                continue;
            }

            var remaining = reservation.RemainingQty;
            var lifted = balance.ReleaseReserved(remaining);
            if (lifted.IsFailure)
            {
                continue;
            }

            await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationReleased),
                new InventoryReservationReleased(_tenant.TenantId, reservation.Id, reservation.SkuId,
                    reservation.StoreId, remaining, DateTimeOffset.UtcNow), ct);
            expired++;
        }

        if (expired > 0)
        {
            await _uow.SaveChangesAsync(ct);
        }

        return Result<int>.Success(expired);
    }
}
