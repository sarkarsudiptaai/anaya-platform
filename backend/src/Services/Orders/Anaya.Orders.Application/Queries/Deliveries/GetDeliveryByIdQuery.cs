using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Deliveries;

public sealed record GetDeliveryByIdQuery(Guid DeliveryId) : IQuery<DeliveryResponse>;

public sealed class GetDeliveryByIdQueryValidator : AbstractValidator<GetDeliveryByIdQuery>
{
    public GetDeliveryByIdQueryValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
    }
}

public sealed class GetDeliveryByIdQueryHandler
    : IRequestHandler<GetDeliveryByIdQuery, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;

    public GetDeliveryByIdQueryHandler(IDeliveryRepository deliveries)
    {
        _deliveries = deliveries;
    }

    public async Task<Result<DeliveryResponse>> Handle(GetDeliveryByIdQuery query,
        CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(query.DeliveryId, ct);
        if (delivery is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        }

        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
