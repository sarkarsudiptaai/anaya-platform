using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Reservations;

public sealed record GetReservationByIdQuery(Guid ReservationId) : IQuery<StockReservationResponse>;

public sealed class GetReservationByIdQueryValidator : AbstractValidator<GetReservationByIdQuery>
{
    public GetReservationByIdQueryValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
    }
}

public sealed class GetReservationByIdQueryHandler : IRequestHandler<GetReservationByIdQuery, Result<StockReservationResponse>>
{
    private readonly IStockReservationRepository _reservations;

    public GetReservationByIdQueryHandler(IStockReservationRepository reservations)
    {
        _reservations = reservations;
    }

    public async Task<Result<StockReservationResponse>> Handle(GetReservationByIdQuery query, CancellationToken ct)
    {
        var reservation = await _reservations.GetByIdAsync(query.ReservationId, ct);
        if (reservation is null)
        {
            return Result<StockReservationResponse>.Failure(Errors.NotFound("StockReservation"));
        }

        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}
