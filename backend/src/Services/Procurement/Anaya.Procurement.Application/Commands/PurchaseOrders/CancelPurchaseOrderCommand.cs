using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>Cancels a DRAFT or SENT order. An order with received stock cannot be cancelled — use a supplier return instead. No outbox event.</summary>
public sealed record CancelPurchaseOrderCommand(Guid PurchaseOrderId) : ICommand<PurchaseOrderResponse>;

public sealed class CancelPurchaseOrderCommandValidator : AbstractValidator<CancelPurchaseOrderCommand>
{
    public CancelPurchaseOrderCommandValidator()
    {
        RuleFor(x => x.PurchaseOrderId).NotEmpty();
    }
}

public sealed class CancelPurchaseOrderCommandHandler : IRequestHandler<CancelPurchaseOrderCommand, Result<PurchaseOrderResponse>>
{
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public CancelPurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, IUnitOfWork uow)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(CancelPurchaseOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {cmd.PurchaseOrderId} was not found."));
        }

        var cancelled = order.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<PurchaseOrderResponse>.Failure(cancelled.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        return Result<PurchaseOrderResponse>.Success(PurchaseOrderResponse.From(order, lines.Items));
    }
}
