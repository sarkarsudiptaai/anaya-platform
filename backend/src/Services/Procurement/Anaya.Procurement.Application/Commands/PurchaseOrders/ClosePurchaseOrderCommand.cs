using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>Closes a fully received order (RECEIVED → CLOSED). No outbox event.</summary>
public sealed record ClosePurchaseOrderCommand(Guid PurchaseOrderId) : ICommand<PurchaseOrderResponse>;

public sealed class ClosePurchaseOrderCommandValidator : AbstractValidator<ClosePurchaseOrderCommand>
{
    public ClosePurchaseOrderCommandValidator()
    {
        RuleFor(x => x.PurchaseOrderId).NotEmpty();
    }
}

public sealed class ClosePurchaseOrderCommandHandler : IRequestHandler<ClosePurchaseOrderCommand, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public ClosePurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(ClosePurchaseOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {cmd.PurchaseOrderId} was not found."));
        }

        var closed = order.Close();
        if (closed.IsFailure)
        {
            return Result<PurchaseOrderResponse>.Failure(closed.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, lines.Items));
    }
}
