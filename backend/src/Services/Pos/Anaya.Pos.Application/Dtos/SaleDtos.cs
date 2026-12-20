using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

/// <summary>InvoiceNumber may be empty/"AUTO": the server allocates the
/// series serial at completion (S-E2.7); a draft placeholder is shown
/// until then and an abandoned draft burns no number.</summary>
public sealed record CreateSaleRequest(string InvoiceNumber, Guid StoreId, Guid TillId,
    Guid DaySessionId, Guid? CustomerId, bool OfflineCreated, string IdempotencyKey,
    bool IsTraining = false, string? CustomerPhone = null);

/// <summary>Slice 10 Part B (S-E13.5): attach/change/clear the sale's
/// customer. CustomerId null = walk-in (one tap). Phone is the normalised
/// D-3 identity snapshot from the Customer lookup/quick-create.</summary>
public sealed record AttachCustomerRequest(Guid? CustomerId, string? CustomerPhone = null);

/// <summary>UnitPrice/TaxRate are client claims only (Slice 6): online
/// the server resolves price from the store price list and GST from the
/// HSN master; a differing claim is recorded, not billed. OverridePrice/
/// OverrideTaxRate take effect only with a manager approver token
/// (pos.price.override / pos.tax.override) + OverrideReason, audited.</summary>
public sealed record AddSaleLineRequest(Guid SkuId, decimal Qty, decimal UnitPrice,
    decimal Discount, decimal TaxRate, Guid? BatchId,
    string? DiscountReasonCode = null, decimal? OverridePrice = null,
    decimal? OverrideTaxRate = null, string? OverrideReason = null,
    string? CustomerStateCode = null, Guid? SellUomId = null,
    decimal PackMultiplier = 1m, string? SerialNumber = null,
    DateOnly? ExpiryDate = null);

public sealed record AddSalePaymentRequest(string Method, decimal Amount, string? Reference,
    string? Status, DateOnly? DueDate = null);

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
    long? DeviceSequence = null, DateOnly? BusinessDate = null,
    Guid? CashierId = null, Guid? ShiftId = null, bool IsTraining = false,
    string? HoldReason = null, string? RecallCode = null,
    DateTimeOffset? HoldExpiresAt = null, string? InvoiceSeries = null,
    long? InvoiceSerial = null, int ReceiptPrintCount = 0,
    bool DrawerKick = false, string? CustomerPhone = null,
    DateTimeOffset? CustomerAttachedAt = null)
{
    public static SaleResponse From(Sale e, bool drawerKick = false) => new(
        e.Id, e.InvoiceNumber, e.StoreId, e.TillId,
        e.DaySessionId, e.CustomerId, e.Status, e.Subtotal, e.DiscountTotal, e.TaxTotal,
        e.GrandTotal, e.OfflineCreated, e.SyncedAt, e.IdempotencyKey, e.CreatedAt,
        e.UpdatedAt, e.Version, e.DeviceId, e.ClientDocumentId, e.DeviceSequence,
        e.BusinessDate, e.CashierId, e.ShiftId, e.IsTraining, e.HoldReason,
        e.RecallCode, e.HoldExpiresAt, e.InvoiceSeries, e.InvoiceSerial,
        e.ReceiptPrintCount, drawerKick, e.CustomerPhone,
        e.CustomerAttachedAt);
}

public sealed record SaleLineResponse(Guid Id, Guid SaleId, Guid SkuId, decimal Qty,
    decimal QtyReturned, decimal UnitPrice, decimal Discount, decimal TaxRate,
    decimal TaxAmount, decimal LineTotal, Guid? BatchId, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version,
    string? HsnCode = null, decimal TaxableValue = 0, decimal CgstAmount = 0,
    decimal SgstAmount = 0, decimal IgstAmount = 0, decimal CessAmount = 0,
    bool TaxInclusive = false, string PriceSource = "CLIENT",
    Guid? PriceListId = null, long? PackVersion = null,
    decimal? ClientUnitPrice = null, string? DiscountReasonCode = null,
    string? PromotionCode = null, Guid? SellUomId = null,
    decimal PackMultiplier = 1m, string? SerialNumber = null,
    DateOnly? ExpiryDate = null)
{
    public static SaleLineResponse From(SaleLine e) => new(e.Id, e.SaleId, e.SkuId, e.Qty,
        e.QtyReturned, e.UnitPrice, e.Discount, e.TaxRate, e.TaxAmount, e.LineTotal,
        e.BatchId, e.CreatedAt, e.UpdatedAt, e.Version, e.HsnCode, e.TaxableValue,
        e.CgstAmount, e.SgstAmount, e.IgstAmount, e.CessAmount, e.TaxInclusive,
        e.PriceSource, e.PriceListId, e.PackVersion, e.ClientUnitPrice,
        e.DiscountReasonCode, e.PromotionCode, e.SellUomId, e.PackMultiplier,
        e.SerialNumber, e.ExpiryDate);
}

public sealed record SalePaymentResponse(Guid Id, Guid SaleId, string Method, decimal Amount,
    string? Reference, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version, DateOnly? DueDate = null)
{
    public static SalePaymentResponse From(SalePayment e) => new(e.Id, e.SaleId, e.Method,
        e.Amount, e.Reference, e.Status, e.CreatedAt, e.UpdatedAt, e.Version, e.DueDate);
}
