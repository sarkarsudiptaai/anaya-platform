using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Application.Consumers;

/// <summary>
/// Slice A: auto draft PO from an approved replenishment suggestion.
/// Human approval already happened in Planning (maker); this creates a
/// DRAFT PO only — submit/approve (checker) remain human acts, and unit
/// cost is 0 for the buyer to price before submitting (never invented).
/// Idempotent via inbox + deterministic PO number/idempotency key from
/// the suggestion id. A suggestion with no supplier linkage (or a
/// non-PO source kind, e.g. transfer) cannot draft a PO: it fails
/// loudly to the DLQ instead of silently dropping the approval.
/// </summary>
public sealed class ReplenishmentApprovedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _lines;
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ReplenishmentApprovedHandler(IInboxStore inbox,
        IPurchaseOrderRepository orders, IPurchaseOrderLineRepository lines,
        ISupplierRepository suppliers, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox; _orders = orders; _lines = lines;
        _suppliers = suppliers; _uow = uow; _outbox = outbox;
    }

    public static string PoNumberFor(Guid suggestionId) =>
        $"REPL-{suggestionId:N}"[..21].ToUpperInvariant();

    public async Task<Result> HandleAsync(ReplenishmentApproved evt,
        CancellationToken ct = default)
    {
        var eventId = $"ReplenishmentApproved:{evt.ReplenishmentSuggestionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success();
        if (!string.IsNullOrWhiteSpace(evt.SourceKind)
            && !string.Equals(evt.SourceKind, "PO", StringComparison.OrdinalIgnoreCase))
            return Result.Failure(Errors.Validation(
                $"Replenishment {evt.ReplenishmentSuggestionId} source kind " +
                $"{evt.SourceKind} is not PO; no draft PO created."));
        if (evt.SupplierId is null || evt.SupplierId == Guid.Empty)
            return Result.Failure(Errors.Validation(
                $"Replenishment {evt.ReplenishmentSuggestionId} has no supplier " +
                "linkage; set the replenishment parameter supplier and replay " +
                "from the DLQ to draft the PO."));
        if (evt.SuggestedQty <= 0)
            return Result.Failure(Errors.Validation(
                "Approved suggestion quantity must be > 0."));
        if (!await _suppliers.ExistsAsync(s => s.Id == evt.SupplierId.Value, ct))
            return Result.Failure(Errors.Validation(
                $"Supplier {evt.SupplierId} does not exist in Procurement."));

        var poNumber = PoNumberFor(evt.ReplenishmentSuggestionId);
        var existing = await _orders.ListAsync(
            o => o.PoNumber == poNumber, new PaginationParams(1, 1), ct);
        if (existing.Items.Count > 0)
        {
            await _uow.SaveChangesAsync(ct); // inbox row only
            return Result.Success();
        }

        var created = Domain.PurchaseOrder.Create(poNumber, evt.SupplierId.Value,
            evt.StoreId, DateOnly.FromDateTime(DateTime.UtcNow), null,
            $"replenishment:{evt.ReplenishmentSuggestionId:N}");
        if (created.IsFailure) return Result.Failure(created.Error!);
        var order = created.Value!;
        order.TenantId = evt.TenantId;
        var line = Domain.PurchaseOrderLine.Create(order.Id, evt.SkuId, null,
            evt.SuggestedQty, 0m);
        if (line.IsFailure) return Result.Failure(line.Error!);
        line.Value!.TenantId = evt.TenantId;
        order.RecalculateTotal(new[] { line.Value });
        _orders.Add(order);
        _lines.Add(line.Value);
        await _outbox.AddAsync("PurchaseOrder", order.Id,
            nameof(ProcurementPurchaseOrderCreated),
            new ProcurementPurchaseOrderCreated(evt.TenantId, order.Id,
                order.PoNumber, order.SupplierId, order.TotalAmount,
                DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
