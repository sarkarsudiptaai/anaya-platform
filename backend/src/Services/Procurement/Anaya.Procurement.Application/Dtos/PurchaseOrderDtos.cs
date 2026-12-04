using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record PurchaseOrderLineResponse(Guid Id, Guid PoId, Guid SkuId, Guid? UomId,
    decimal QtyOrdered, decimal QtyReceived, decimal UnitCost, decimal LineTotal,
    DateTimeOffset CreatedAt)
{
    public static PurchaseOrderLineResponse From(PurchaseOrderLine l) =>
        new(l.Id, l.PoId, l.SkuId, l.UomId, l.QtyOrdered, l.QtyReceived, l.UnitCost,
            l.LineTotal, l.CreatedAt);
}

public sealed record PurchaseOrderResponse(Guid Id, string PoNumber, Guid SupplierId, Guid StoreId,
    string Status, DateOnly OrderDate, DateOnly? ExpectedDate, decimal TotalAmount,
    Guid? ApprovedBy, string? IdempotencyKey,
    IReadOnlyList<PurchaseOrderLineResponse> Lines,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    /// <summary>
    /// Lines are populated by GetById. List responses pass an empty list — use
    /// GetById when the lines are needed.
    /// </summary>
    public static PurchaseOrderResponse From(PurchaseOrder po, IReadOnlyList<PurchaseOrderLine> lines) =>
        new(po.Id, po.PoNumber, po.SupplierId, po.StoreId, po.Status, po.OrderDate,
            po.ExpectedDate, po.TotalAmount, po.ApprovedBy, po.IdempotencyKey,
            lines.Select(PurchaseOrderLineResponse.From).ToList(),
            po.CreatedAt, po.UpdatedAt, po.Version);
}

public sealed record CreatePurchaseOrderLineItem(Guid SkuId, Guid? UomId, decimal QtyOrdered, decimal UnitCost);

public sealed record CreatePurchaseOrderRequest(string PoNumber, Guid SupplierId, Guid StoreId,
    DateOnly OrderDate, DateOnly? ExpectedDate, string? IdempotencyKey,
    IReadOnlyList<CreatePurchaseOrderLineItem> Lines);

/// <summary>
/// Updating a DRAFT order replaces its whole line set (the old lines are
/// removed, the new ones added) and recomputes the total. PO number, supplier
/// and store never change after creation.
/// </summary>
public sealed record UpdatePurchaseOrderRequest(DateOnly OrderDate, DateOnly? ExpectedDate,
    IReadOnlyList<CreatePurchaseOrderLineItem> Lines);
