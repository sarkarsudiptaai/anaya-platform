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
    private readonly IOrderRepository? _orders;
    private readonly IOrderInvoiceRepository? _invoices;
    private readonly ICodCollectionRepository? _cod;

    public CreateDeliveryCommandHandler(IDeliveryRepository deliveries,
        IFulfilmentRepository fulfilments, IUnitOfWork uow,
        IOrderRepository? orders = null, IOrderInvoiceRepository? invoices = null,
        ICodCollectionRepository? cod = null)
    {
        _deliveries = deliveries;
        _fulfilments = fulfilments;
        _uow = uow;
        _orders = orders;
        _invoices = invoices;
        _cod = cod;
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

        // Slice 9 (S-E7.12): COD amount due derives from the invoice grand
        // total (fallback order total) and a collection record opens DUE.
        if (_orders is not null && _cod is not null)
        {
            var order = await _orders.GetByIdAsync(fulfilment.OrderId, ct);
            if (order is not null && order.PaymentMode == Domain.Order.Cod)
            {
                var due = order.TotalAmount;
                if (_invoices is not null)
                {
                    var invoices = await _invoices.ListAsync(
                        i => i.OrderId == order.Id
                            && i.Status != Domain.OrderInvoice.Cancelled,
                        new PaginationParams(1, 1), ct);
                    if (invoices.Items.Count > 0)
                        due = invoices.Items[0].GrandTotal - invoices.Items[0].RefundedAmount;
                }
                delivery.SetCodAmountDue(due);
                var collection = Domain.CodCollection.Create(delivery.Id, order.Id, due);
                if (collection.IsSuccess) _cod.Add(collection.Value!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryResponse>.Success(DeliveryResponse.From(delivery));
    }
}
