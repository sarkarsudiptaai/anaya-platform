using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Deliveries;

/// <summary>Moves a CREATED delivery in transit.</summary>
public sealed record MarkDeliveryInTransitCommand(Guid DeliveryId)
    : ICommand<DeliveryResponse>;

public sealed class MarkDeliveryInTransitCommandValidator
    : AbstractValidator<MarkDeliveryInTransitCommand>
{
    public MarkDeliveryInTransitCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
    }
}

public sealed class MarkDeliveryInTransitCommandHandler
    : IRequestHandler<MarkDeliveryInTransitCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;

    public MarkDeliveryInTransitCommandHandler(IDeliveryRepository deliveries,
        IUnitOfWork uow)
    {
        _deliveries = deliveries;
        _uow = uow;
    }

    public async Task<Result<DeliveryResponse>> Handle(MarkDeliveryInTransitCommand cmd,
        CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        }

        var moved = delivery.MarkInTransit();
        if (moved.IsFailure)
        {
            return Result<DeliveryResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
