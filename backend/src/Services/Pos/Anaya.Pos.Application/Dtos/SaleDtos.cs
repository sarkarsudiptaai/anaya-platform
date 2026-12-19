using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

public sealed record CreateSaleRequest(string InvoiceNumber, Guid StoreId, Guid TillId,
    Guid DaySessionId, Guid? CustomerId, bool OfflineCreated, string IdempotencyKey);

public sealed record AddSaleLineRequest(Guid SkuId, decimal Qty, decimal UnitPrice,
    decimal Discount, decimal TaxRate, Guid? BatchId);

public sealed record AddSalePaymentRequest(string Method, decimal Amount, string? Reference,
    string? Status);

public sealed record UpdateSalePaymentStatusRequest(string Status);

/// <summary>VoidedBy is the JWT actor; ApprovedBy is the manager who
/// authenticated with their own token (X-Approver-Authorization). Neither is
/// accepted from the body (Slice 3, S-E2.1) — a forged GUID here is ignored
/// by JSON binding because the fields no longer exist.</summary>
public sealed record VoidSaleRequest(string ReasonCode);

public sealed record SaleResponse(Guid Id, string InvoiceNumber, Guid StoreId, Guid TillId,
    Guid? DaySessionId, Guid? CustomerId, string Status, decimal Subtotal,
    decimal DiscountTotal, decimal TaxTotal, decimal GrandTotal, bool OfflineCreated,
    DateTimeOffset? SyncedAt, string IdempotencyKey, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version,
    Guid? DeviceId = null, Guid? ClientDocumentId = null,
    long? DeviceSequence = null, DateOnly? BusinessDate = null)
{
    public static SaleResponse From(Sale e) => new(e.Id, e.InvoiceNumber, e.StoreId, e.TillId,
        e.DaySessionId, e.CustomerId, e.Status, e.Subtotal, e.DiscountTotal, e.TaxTotal,
        e.GrandTotal, e.OfflineCreated, e.SyncedAt, e.IdempotencyKey, e.CreatedAt,
        e.UpdatedAt, e.Version, e.DeviceId, e.ClientDocumentId, e.DeviceSequence,
        e.BusinessDate);
}

public sealed record SaleLineResponse(Guid Id, Guid SaleId, Guid SkuId, decimal Qty,
    decimal QtyReturned, decimal UnitPrice, decimal Discount, decimal TaxRate,
    decimal TaxAmount, decimal LineTotal, Guid? BatchId, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version)
{
    public static SaleLineResponse From(SaleLine e) => new(e.Id, e.SaleId, e.SkuId, e.Qty,
        e.QtyReturned, e.UnitPrice, e.Discount, e.TaxRate, e.TaxAmount, e.LineTotal,
        e.BatchId, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record SalePaymentResponse(Guid Id, Guid SaleId, string Method, decimal Amount,
    string? Reference, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version)
{
    public static SalePaymentResponse From(SalePayment e) => new(e.Id, e.SaleId, e.Method,
        e.Amount, e.Reference, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
