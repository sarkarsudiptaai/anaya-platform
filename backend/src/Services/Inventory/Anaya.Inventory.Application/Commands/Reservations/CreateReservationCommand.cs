using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Reservations;

/// <summary>
/// Holds stock for a sale or order. The reservation is ACTIVE the moment it is
/// created — first confirmed reservation wins — and the quantity must be
/// available (physical − reserved − allocated − quarantined). POS may not break
/// another channel's reservation: only the owning reservation can ever consume
/// this hold. Emits <c>InventoryReservationCreated</c>.
/// </summary>
public sealed record CreateReservationCommand(CreateReservationRequest Request)
    : ICommand<StockReservationResponse>;

public sealed class CreateReservationCommandValidator : AbstractValidator<CreateReservationCommand>
{
    public CreateReservationCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.SourceType).Must(s => s is Domain.StockReservation.Pos
                or Domain.StockReservation.B2B or Domain.StockReservation.Oms)
            .WithMessage("SourceType must be POS, B2B or OMS.");
        RuleFor(x => x.Request.SourceId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.ExpiresAt).GreaterThan(DateTimeOffset.UtcNow)
            .When(x => x.Request.ExpiresAt.HasValue)
            .WithMessage("ExpiresAt must be in the future.");
    }
}

public sealed class CreateReservationCommandHandler : IRequestHandler<CreateReservationCommand, Result<StockReservationResponse>>
{
    private readonly IStockReservationRepository _reservations;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateReservationCommandHandler(IStockReservationRepository reservations,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reservations = reservations;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockReservationResponse>> Handle(CreateReservationCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var balance = await _posting.GetOrCreateBalanceAsync(request.SkuId, request.StoreId, ct);
        if (balance.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(balance.Error!);
        }

        var created = Domain.StockReservation.Create(request.SkuId, request.StoreId,
            request.SourceType, request.SourceId, request.Qty,
            request.ExpiresAt ?? DateTimeOffset.UtcNow.Add(Domain.StockReservation.DefaultTtl(request.SourceType)));
        if (created.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(created.Error!);
        }

        var reserved = balance.Value!.Reserve(request.Qty);
        if (reserved.IsFailure)
        {
            return Result<StockReservationResponse>.Failure(reserved.Error!);
        }

        var reservation = created.Value!;
        _reservations.Add(reservation);

        await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationCreated),
            new InventoryReservationCreated(_tenant.TenantId, reservation.Id, reservation.SkuId,
                reservation.StoreId, reservation.SourceType, reservation.SourceId,
                reservation.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}
