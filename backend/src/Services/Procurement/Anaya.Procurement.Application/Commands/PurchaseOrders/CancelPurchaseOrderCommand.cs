using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.PurchaseOrders;

/// <summary>Cancels a DRAFT or SENT order. An order with received stock cannot be cancelled — use a supplier return instead. Slice A guard: a pending (unposted: DRAFT/QC_PENDING) GRN against the PO also blocks cancel — post or reject the GRN first, so goods physically received are never orphaned by a cancelled PO. No outbox event.</summary>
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
    private readonly IGoodsReceiptRepository? _receipts;
    private readonly IUnitOfWork _uow;

    public CancelPurchaseOrderCommandHandler(IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository lines, IUnitOfWork uow,
        IGoodsReceiptRepository? receipts = null)
    {
        _orders = orders;
        _lines = lines;
        _uow = uow;
        _receipts = receipts;
    }

    public async Task<Result<PurchaseOrderResponse>> Handle(CancelPurchaseOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result<PurchaseOrderResponse>.Failure(Errors.NotFound($"Purchase order {cmd.PurchaseOrderId} was not found."));
        }

        if (_receipts is not null)
        {
            var pending = await _receipts.ListAsync(
                g => g.PoId == order.Id
                    && (g.Status == Domain.GoodsReceipt.Draft
                        || g.Status == Domain.GoodsReceipt.QcPending),
                new PaginationParams(1, 1), ct);
            if (pending.Items.Count > 0)
                return Result<PurchaseOrderResponse>.Failure(Errors.Conflict(
                    $"Purchase order has a pending (unposted) goods receipt " +
                    $"{pending.Items[0].Id} ({pending.Items[0].Status}); post or " +
                    "reject it before cancelling the PO."));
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
