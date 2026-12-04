using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Reservations;

/// <summary>
/// Gives up a reservation (order cancelled, sale abandoned): the hold lifts,
/// the stock returns to available, and <c>InventoryReservationReleased</c> is
/// emitted. Nothing moves physically.
/// </summary>
public sealed record ReleaseReservationCommand(Guid ReservationId) : ICommand<StockReservationResponse>;

public sealed class ReleaseReservationCommandValidator : AbstractValidator<ReleaseReservationCommand>
{
    public ReleaseReservationCommandValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
    }
}

public sealed class ReleaseReservationCommandHandler : IRequestHandler<ReleaseReservationCommand, Result<StockReservationResponse>>
{
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReleaseReservationCommandHandler(IStockReservationRepository reservations,
        IStockBalanceRepository balances, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _reservations = reservations;
        _balances = balances;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockReservationResponse>> Handle(ReleaseReservationCommand cmd, CancellationToken ct)
    {
        var reservation = await _reservations.GetByIdAsync(cmd.ReservationId, ct);
        if (reservation is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockReservation"));
        }

        var released = reservation.Release();
        if (released.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(released.Error!);
        }

        var balance = await _balances.GetBySkuStoreAsync(reservation.SkuId, reservation.StoreId, ct);
        if (balance is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var lifted = balance.ReleaseReserved(reservation.Qty);
        if (lifted.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(lifted.Error!);
        }

        await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationReleased),
            new InventoryReservationReleased(_tenant.TenantId, reservation.Id, reservation.SkuId,
                reservation.StoreId, reservation.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}
