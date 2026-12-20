using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>
/// Posts a QC_PENDING receipt: every line must have a QC decision first.
/// Accepted quantities flow into the purchase order lines (the ordered
/// quantity is the ceiling — over-receipt fails the whole post, nothing is
/// saved), the order status recomputes, and outbox
/// <c>ProcurementGoodsReceived</c> carries the accepted lines for Inventory.
/// </summary>
public sealed record PostGoodsReceiptCommand(Guid GoodsReceiptId) : ICommand<GoodsReceiptResponse>;

public sealed class PostGoodsReceiptCommandValidator : AbstractValidator<PostGoodsReceiptCommand>
{
    public PostGoodsReceiptCommandValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
    }
}

public sealed class PostGoodsReceiptCommandHandler : IRequestHandler<PostGoodsReceiptCommand, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _poLines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PostGoodsReceiptCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository poLines, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _receipts = receipts;
        _lines = lines;
        _orders = orders;
        _poLines = poLines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(PostGoodsReceiptCommand cmd, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(cmd.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.NotFound($"Goods receipt {cmd.GoodsReceiptId} was not found."));
        }

        if (receipt.Status != Domain.GoodsReceipt.QcPending)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                $"Only a QC_PENDING goods receipt can be posted (current status: {receipt.Status})."));
        }

        var lines = await _lines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        if (lines.Items.Any(l => !l.IsQcDecided))
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                "All receipt lines must have a QC decision before posting."));
        }

        var order = await _orders.GetByIdAsync(receipt.PoId, ct);
        if (order is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation("Purchase order does not exist."));
        }

        if (order.Status is not (Domain.PurchaseOrder.Sent or Domain.PurchaseOrder.PartiallyReceived))
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                $"Goods cannot be posted against a purchase order in status {order.Status}."));
        }

        var poLines = await _poLines.ListAsync(l => l.PoId == order.Id,
            new PaginationParams(1, 500), ct);
        var poLineById = poLines.Items.ToDictionary(l => l.Id);

        // Apply accepted quantities. Any over-receipt fails the whole post and
        // nothing is saved (single SaveChanges at the end).
        foreach (var line in lines.Items)
        {
            if (line.QtyAccepted <= 0)
            {
                continue;
            }

            if (!poLineById.TryGetValue(line.PoLineId, out var poLine))
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                    "Purchase order line does not exist."));
            }

            var received = poLine.Receive(line.QtyAccepted);
            if (received.IsFailure)
            {
                return Result<GoodsReceiptResponse>.Failure(received.Error!);
            }
        }

        var status = poLines.Items.All(l => l.IsFullyReceived)
            ? order.MarkReceived()
            : order.MarkPartiallyReceived();
        if (status.IsFailure)
        {
            return Result<GoodsReceiptResponse>.Failure(status.Error!);
        }

        var posted = receipt.Post();
        if (posted.IsFailure)
        {
            return Result<GoodsReceiptResponse>.Failure(posted.Error!);
        }

        var acceptedLines = lines.Items
            .Where(l => l.QtyAccepted > 0)
            .Select(l => new ProcurementGoodsReceivedLineItem(l.SkuId, l.PoLineId, l.QtyAccepted, l.BatchId,
                poLineById.TryGetValue(l.PoLineId, out var pol) ? pol.UnitCost : null))
            .ToList();
        await _outbox.AddAsync("GoodsReceipt", receipt.Id, nameof(ProcurementGoodsReceived),
            new ProcurementGoodsReceived(_tenant.TenantId, receipt.Id, receipt.GrnNumber,
                receipt.PoId, receipt.StoreId, acceptedLines, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, lines.Items));
    }
}
