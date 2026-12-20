using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Application.Consumers;

/// <summary>
/// Downstream consumer for offline scan-to-receive (Slice 7, S-E6.3,
/// landing the S-E4.5 deferral): a RECEIVE_DRAFT ingested from an
/// enrolled handheld becomes a DRAFT goods receipt against the
/// referenced purchase order (Reference = PO id), lines matched to PO
/// lines by ReferenceLineId or SKU. It stays DRAFT — QC and posting are
/// human acts (stock moves only on GRN post, L-leg via
/// ProcurementGoodsReceived). Over-receipt scan guard: cumulative
/// accepted (already received + this draft) may not exceed ordered;
/// a breach fails the document loudly instead of creating a GRN that
/// can never post. Idempotent via inbox + GRN idempotency key.
/// Other document types belong to other services' consumers — acked.
/// </summary>
public sealed class PosOfflineDocumentIngestedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _poLines;
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _receiptLines;
    private readonly IUnitOfWork _uow;

    public PosOfflineDocumentIngestedHandler(IInboxStore inbox,
        IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository poLines,
        IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository receiptLines, IUnitOfWork uow)
    {
        _inbox = inbox; _orders = orders; _poLines = poLines;
        _receipts = receipts; _receiptLines = receiptLines; _uow = uow;
    }

    public async Task<Result> HandleAsync(PosOfflineDocumentIngested evt,
        CancellationToken ct = default)
    {
        var type = (evt.DocumentType ?? string.Empty).Trim().ToUpperInvariant();
        if (type != "RECEIVE_DRAFT") return Result.Success();
        var eventId = $"PosOfflineDocumentIngested:{evt.IngestionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success();
        var lines = evt.Lines ?? Array.Empty<PosOfflineDocumentLineItem>();
        if (lines.Count == 0)
            return Result.Failure(Errors.Validation(
                "RECEIVE_DRAFT carries no scanned lines; refusing to guess."));
        if (!Guid.TryParse(evt.Reference, out var poId))
            return Result.Failure(Errors.Validation(
                "RECEIVE_DRAFT reference must name the purchase order id " +
                "the goods were scanned against."));
        var order = await _orders.GetByIdAsync(poId, ct);
        if (order is null)
            return Result.Failure(Errors.Validation(
                $"Purchase order {poId} does not exist."));
        if (order.Status is not (PurchaseOrder.Sent
                or PurchaseOrder.PartiallyReceived))
            return Result.Failure(Errors.Validation(
                $"Goods cannot be received against a purchase order in " +
                $"status {order.Status}."));
        if (evt.StoreId != Guid.Empty && order.StoreId != evt.StoreId)
            return Result.Failure(Errors.Validation(
                "Handheld store does not match the purchase order's store."));

        var poLineRows = new List<PurchaseOrderLine>();
        var page = 1;
        while (true)
        {
            var result = await _poLines.ListAsync(l => l.PoId == poId,
                new PaginationParams(page, 100), ct);
            poLineRows.AddRange(result.Items);
            if (poLineRows.Count >= result.Total || result.Items.Count == 0)
                break;
            page++;
        }

        // Resolve + validate every scanned line before creating anything.
        var resolved = new List<(PurchaseOrderLine PoLine,
            PosOfflineDocumentLineItem Line)>();
        foreach (var group in lines.GroupBy(l => l.ReferenceLineId ?? l.SkuId))
        {
            var qty = group.Sum(l => l.Qty);
            var first = group.First();
            var poLine = first.ReferenceLineId is { } lineId
                ? poLineRows.FirstOrDefault(l => l.Id == lineId)
                : poLineRows.FirstOrDefault(l => l.SkuId == first.SkuId);
            if (poLine is null)
                return Result.Failure(Errors.Validation(
                    $"Scanned SKU {first.SkuId} is not on purchase order " +
                    $"{order.PoNumber}; receive it against the right PO " +
                    "or add it through a manager."));
            if (qty <= 0)
                return Result.Failure(Errors.Validation(
                    $"Scanned quantity for SKU {first.SkuId} is not positive."));
            if (poLine.QtyReceived + qty > poLine.QtyOrdered)
                return Result.Failure(Errors.Conflict(
                    $"Over-receipt guard: SKU {first.SkuId} ordered " +
                    $"{poLine.QtyOrdered}, already received " +
                    $"{poLine.QtyReceived}, scanned {qty}. Nothing received."));
            resolved.Add((poLine, first with { Qty = qty }));
        }

        var grnNumber = $"GRN-HH-{evt.IngestionId.ToString("N")[..12].ToUpperInvariant()}";
        var created = GoodsReceipt.Create(grnNumber, poId, order.StoreId,
            DateOnly.FromDateTime(evt.OccurredAt.UtcDateTime),
            $"offline-receive:{evt.IngestionId}");
        if (created.IsFailure) return Result.Failure(created.Error!);
        var receipt = created.Value!;
        receipt.TenantId = evt.TenantId;
        _receipts.Add(receipt);
        foreach (var (poLine, line) in resolved)
        {
            var grnLine = GoodsReceiptLine.Create(receipt.Id, poLine.Id,
                poLine.SkuId, line.Qty, line.Qty, line.BatchId);
            if (grnLine.IsFailure) return Result.Failure(grnLine.Error!);
            grnLine.Value!.TenantId = evt.TenantId;
            _receiptLines.Add(grnLine.Value);
        }
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
