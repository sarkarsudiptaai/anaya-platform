using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record GoodsReceiptLineResponse(Guid Id, Guid GrnId, Guid PoLineId, Guid SkuId,
    decimal QtyReceived, decimal QtyAccepted, decimal QtyRejected, Guid? BatchId,
    string QcStatus, DateTimeOffset CreatedAt)
{
    public static GoodsReceiptLineResponse From(GoodsReceiptLine l) =>
        new(l.Id, l.GrnId, l.PoLineId, l.SkuId, l.QtyReceived, l.QtyAccepted,
            l.QtyRejected, l.BatchId, l.QcStatus, l.CreatedAt);
}

public sealed record GoodsReceiptResponse(Guid Id, string GrnNumber, Guid PoId, Guid StoreId,
    DateOnly ReceivedDate, string Status, string? IdempotencyKey,
    IReadOnlyList<GoodsReceiptLineResponse> Lines,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    /// <summary>
    /// Lines are populated by GetById. List responses pass an empty list — use
    /// GetById when the lines are needed.
    /// </summary>
    public static GoodsReceiptResponse From(GoodsReceipt grn, IReadOnlyList<GoodsReceiptLine> lines) =>
        new(grn.Id, grn.GrnNumber, grn.PoId, grn.StoreId, grn.ReceivedDate, grn.Status,
            grn.IdempotencyKey, lines.Select(GoodsReceiptLineResponse.From).ToList(),
            grn.CreatedAt, grn.UpdatedAt, grn.Version);
}

public sealed record CreateGoodsReceiptLineItem(Guid PoLineId, Guid SkuId,
    decimal QtyReceived, decimal QtyAccepted, Guid? BatchId);

public sealed record CreateGoodsReceiptRequest(string GrnNumber, Guid PoId, Guid StoreId,
    DateOnly ReceivedDate, string? IdempotencyKey,
    IReadOnlyList<CreateGoodsReceiptLineItem> Lines);
