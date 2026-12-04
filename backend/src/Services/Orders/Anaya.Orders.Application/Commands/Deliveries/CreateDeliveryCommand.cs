using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Deliveries;

/// <summary>
/// Creates a delivery for a fulfilment. The fulfilment must be DISPATCHED —
/// courier handover happens at dispatch. No outbox event: a CREATED delivery
/// is internal until it is delivered (or fails).
/// </summary>
public sealed record CreateDeliveryCommand(CreateDeliveryRequest Request)
    : ICommand<DeliveryResponse>;

public sealed class CreateDeliveryCommandValidator : AbstractValidator<CreateDeliveryCommand>
{
    public CreateDeliveryCommandValidator()
    {
        RuleFor(x => x.Request.FulfilmentId).NotEmpty();
        RuleFor(x => x.Request.Courier).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.TrackingNumber).MaximumLength(128)
            .When(x => x.Request.TrackingNumber is not null);
    }
}

public sealed class CreateDeliveryCommandHandler
    : IRequestHandler<CreateDeliveryCommand, Result<DeliveryResponse>>
{
    private readonly IDeliveryRepository _deliveries;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;

    public CreateDeliveryCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IUnitOfWork uow)
    {
        _deliveries = deliveries;
        _fulfilments = fulfilments;
        _uow = uow;
    }

    public async Task<Result<DeliveryResponse>> Handle(CreateDeliveryCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var fulfilment = await _fulfilments.GetByIdAsync(request.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<DeliveryResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        if (fulfilment.Status != Domain.Fulfilment.Dispatched)
        {
            return Result<DeliveryResponse>.Failure(Errors.Validation(
                $"A delivery can only be created for a DISPATCHED fulfilment " +
                $"(current status: {fulfilment.Status})."));
        }

        var created = Domain.Delivery.Create(request.FulfilmentId, request.Courier,
            request.TrackingNumber);
        if (created.IsFailure)
        {
            return Result<DeliveryResponse>.Failure(created.Error!);
        }

        var delivery = created.Value!;
        _deliveries.Add(delivery);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
