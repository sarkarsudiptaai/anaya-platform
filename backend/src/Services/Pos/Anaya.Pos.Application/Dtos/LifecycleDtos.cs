using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

// Slice 6 lifecycle DTOs (S-E5.3–S-E5.12, S-E2.5–S-E2.10).

public sealed record OpenShiftRequest(Guid DaySessionId, decimal OpeningFloat);
public sealed record CloseShiftRequest(decimal? HandoverCount, string? Note);

public sealed record ShiftResponse(Guid Id, Guid DaySessionId, Guid StoreId,
    Guid TillId, Guid CashierId, string Status, DateTimeOffset OpenedAt,
    decimal OpeningFloat, DateTimeOffset? ClosedAt, Guid? ClosedBy,
    decimal? HandoverCount, string? HandoverNote, decimal SalesTotal,
    int SalesCount)
{
    public static ShiftResponse From(ShiftSession e, decimal salesTotal = 0,
        int salesCount = 0) => new(e.Id, e.DaySessionId, e.StoreId, e.TillId,
        e.CashierId, e.Status, e.OpenedAt, e.OpeningFloat, e.ClosedAt,
        e.ClosedBy, e.HandoverCount, e.HandoverNote, salesTotal, salesCount);
}

public sealed record HoldSaleRequest(string Reason, string RecallCode);
public sealed record RecallSaleRequest(string RecallCode, Guid? TargetDaySessionId);

public sealed record RecordCashMovementRequest(Guid DaySessionId,
    string MovementType, decimal Amount, string Reason, string? Reference,
    string? Denominations = null);

public sealed record CashMovementResponse(Guid Id, Guid DaySessionId,
    Guid StoreId, Guid TillId, Guid? ShiftId, string MovementType,
    decimal Amount, decimal SignedAmount, string Reason, string? Reference,
    Guid RecordedBy, Guid? ApprovedBy, DateTimeOffset CreatedAt)
{
    public static CashMovementResponse From(CashMovement e) => new(e.Id,
        e.DaySessionId, e.StoreId, e.TillId, e.ShiftId, e.MovementType,
        e.Amount, e.SignedAmount, e.Reason, e.Reference, e.RecordedBy,
        e.ApprovedBy, e.CreatedAt);
}

public sealed record NoSaleRequest(Guid DaySessionId, string Reason);

public sealed record BillDiscountRequest(decimal Amount, string ReasonCode);
public sealed record ApplyPromotionRequest(string PromotionCode);

public sealed record DayReportResponse(Guid DaySessionId, string Kind,
    long? ZNumber, string Snapshot, int PrintCount, bool IsDuplicate);

public sealed record ReceiptResponse(Guid SaleId, string InvoiceNumber,
    string? InvoiceSeries, long? InvoiceSerial, Guid StoreId, Guid TillId,
    Guid? CustomerId, string Status, bool IsTraining, decimal Subtotal,
    decimal DiscountTotal, decimal TaxTotal, decimal GrandTotal,
    IReadOnlyList<SaleLineResponse> Lines,
    IReadOnlyList<SalePaymentResponse> Payments,
    decimal CgstTotal, decimal SgstTotal, decimal IgstTotal,
    decimal CessTotal, int PrintCount, bool IsDuplicate,
    string? ReturnQrPayload);

public sealed record InvoiceGapResponse(Guid StoreId, string FinancialYear,
    string SeriesCode, long AllocatedUpTo, IReadOnlyList<long> MissingSerials);

public sealed record AllocateInvoiceBlockRequest(Guid StoreId, int Count);
public sealed record InvoiceBlockResponse(Guid StoreId, string FinancialYear,
    string SeriesCode, long FirstSerial, long LastSerial);
