using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Reservations;

/// <summary>
/// The sale completes against the reservation: the hold lifts AND the stock
/// leaves physically (ledger OUT row, document type = the reservation's source
/// type, document id = the reservation's source id), and
/// <c>InventoryReservationConsumed</c> is emitted. Only the owning reservation
/// can consume its own hold — a channel can never consume another channel's
/// reservation.
/// </summary>
public sealed record ConsumeReservationCommand(Guid ReservationId) : ICommand<StockReservationResponse>;

public sealed class ConsumeReservationCommandValidator : AbstractValidator<ConsumeReservationCommand>
{
    public ConsumeReservationCommandValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
    }
}

public sealed class ConsumeReservationCommandHandler : IRequestHandler<ConsumeReservationCommand, Result<StockReservationResponse>>
{
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ConsumeReservationCommandHandler(IStockReservationRepository reservations,
        IStockBalanceRepository balances, StockPostingService posting, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reservations = reservations;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockReservationResponse>> Handle(ConsumeReservationCommand cmd, CancellationToken ct)
    {
        var reservation = await _reservations.GetByIdAsync(cmd.ReservationId, ct);
        if (reservation is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockReservation"));
        }

        var consumed = reservation.Consume();
        if (consumed.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(consumed.Error!);
        }

        var balance = await _balances.GetBySkuStoreAsync(reservation.SkuId, reservation.StoreId, ct);
        if (balance is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var taken = balance.ConsumeReserved(reservation.Qty);
        if (taken.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(taken.Error!);
        }

        // The balance move already happened above; this only writes the audit row.
        var outRow = await _posting.PostLedgerOnlyAsync(reservation.SkuId, reservation.StoreId,
            reservation.SourceType, reservation.SourceId, null, Domain.InventoryLedger.Out,
            reservation.Qty, null, null, null);
        if (outRow.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(outRow.Error!);
        }

        await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationConsumed),
            new InventoryReservationConsumed(_tenant.TenantId, reservation.Id, reservation.SkuId,
                reservation.StoreId, reservation.SourceType, reservation.SourceId,
                reservation.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}
