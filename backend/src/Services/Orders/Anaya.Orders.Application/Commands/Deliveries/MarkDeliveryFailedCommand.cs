using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Deliveries;

/// <summary>Marks a CREATED or IN_TRANSIT delivery failed (courier could not deliver).</summary>
public sealed record MarkDeliveryFailedCommand(Guid DeliveryId)
    : ICommand<DeliveryResponse>;

public sealed class MarkDeliveryFailedCommandValidator
    : AbstractValidator<MarkDeliveryFailedCommand>
{
    public MarkDeliveryFailedCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
    }
}

public sealed class MarkDeliveryFailedCommandHandler
    : IRequestHandler<MarkDeliveryFailedCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;

    public MarkDeliveryFailedCommandHandler(IDeliveryRepository deliveries, IUnitOfWork uow)
    {
        _deliveries = deliveries;
        _uow = uow;
    }

    public async Task<Result<DeliveryResponse>> Handle(MarkDeliveryFailedCommand cmd,
        CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.DeliveryId, ct);
        if (delivery is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Delivery"));
        }

        var moved = delivery.MarkFailed();
        if (moved.IsFailure)
        {
            return Result<DeliveryResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
