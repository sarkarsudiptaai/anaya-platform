using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Closes a DELIVERED/PARTIALLY_DELIVERED order. Slice 9 (S-E7.2): no close without an invoice; COD orders also need the collection recorded.</summary>
public sealed record CloseOrderCommand(Guid OrderId) : ICommand<OrderResponse>;

public sealed class CloseOrderCommandValidator : AbstractValidator<CloseOrderCommand>
{
    public CloseOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
    }
}

public sealed class CloseOrderCommandHandler
    : IRequestHandler<CloseOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;
    private readonly IOrderInvoiceRepository? _invoices;
    private readonly ICodCollectionRepository? _cod;

    public CloseOrderCommandHandler(IOrderRepository orders, IUnitOfWork uow,
        IOrderInvoiceRepository? invoices = null, ICodCollectionRepository? cod = null)
    {
        _orders = orders;
        _uow = uow;
        _invoices = invoices;
        _cod = cod;
    }

    public async Task<Result<OrderResponse>> Handle(CloseOrderCommand cmd,
        CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        }

        if (_invoices is not null
            && !await _invoices.ExistsAsync(i => i.OrderId == cmd.OrderId
                && i.Status != Domain.OrderInvoice.Cancelled, ct))
        {
            return Result<OrderResponse>.Failure(Errors.Validation(
                "Order cannot close without a tax invoice (generate the invoice first)."));
        }

        if (order.PaymentMode == Domain.Order.Cod && _cod is not null)
        {
            var collections = await _cod.ListAsync(c => c.OrderId == cmd.OrderId,
                new PaginationParams(1, 100), ct);
            if (collections.Items.All(c => c.Status == Domain.CodCollection.Due))
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "COD order cannot close before the cash collection is recorded."));
        }

        var moved = order.Close();
        if (moved.IsFailure)
        {
            return Result<OrderResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
