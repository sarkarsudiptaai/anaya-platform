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
/// <c>InventoryReservationConsumed</c> is emitted with the quantity consumed.
/// Only the owning reservation can consume its own hold — a channel can never
/// consume another channel's reservation. <c>Qty</c> null consumes the whole
/// remaining hold; a quantity consumes partially (split fulfilment, L5) and
/// the reservation stays ACTIVE until the remaining quantity reaches zero.
/// </summary>
public sealed record ConsumeReservationCommand(Guid ReservationId, decimal? Qty = null)
    : ICommand<StockReservationResponse>;

public sealed class ConsumeReservationCommandValidator : AbstractValidator<ConsumeReservationCommand>
{
    public ConsumeReservationCommandValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Qty).GreaterThan(0).When(x => x.Qty.HasValue)
            .WithMessage("Qty must be greater than zero when given.");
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

        var balance = await _balances.GetBySkuStoreAsync(reservation.SkuId, reservation.StoreId, ct);
        if (balance is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var qty = cmd.Qty ?? reservation.RemainingQty;
        var consumed = reservation.ConsumePartial(qty);
        if (consumed.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(consumed.Error!);
        }

        var taken = balance.ConsumeReserved(qty);
        if (taken.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(taken.Error!);
        }

        // The balance move already happened above; this only writes the audit row.
        var outRow = await _posting.PostLedgerOnlyAsync(reservation.SkuId, reservation.StoreId,
            reservation.SourceType, reservation.SourceId, null, Domain.InventoryLedger.Out,
            qty, null, null, null);
        if (outRow.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(outRow.Error!);
        }

        await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationConsumed),
            new InventoryReservationConsumed(_tenant.TenantId, reservation.Id, reservation.SkuId,
                reservation.StoreId, reservation.SourceType, reservation.SourceId,
                qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}
