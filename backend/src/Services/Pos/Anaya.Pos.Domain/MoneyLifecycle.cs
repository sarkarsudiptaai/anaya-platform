using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Cashier shift inside a day session (Slice 6, S-E5.3): sign-on/off with a
/// drawer float, blind handover count at sign-off, per-cashier tender
/// totals derived from sales stamped with the shift. One OPEN shift per
/// till (DB partial-unique index); a second cashier signs on only after
/// the first signs off, so variance/voids stay attributable.
/// </summary>
public sealed class ShiftSession : IAuditable
{
    public const string Open = "OPEN";
    public const string Closed = "CLOSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DaySessionId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid TillId { get; private set; }
    public Guid CashierId { get; private set; }
    public string Status { get; private set; } = Open;
    public DateTimeOffset OpenedAt { get; private set; }
    public decimal OpeningFloat { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    /// <summary>Blind handover count declared by the outgoing cashier.</summary>
    public decimal? HandoverCount { get; private set; }
    public string? HandoverNote { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private ShiftSession() { }

    public static Result<ShiftSession> Create(Guid daySessionId, Guid storeId,
        Guid tillId, Guid cashierId, decimal openingFloat)
    {
        if (daySessionId == Guid.Empty || storeId == Guid.Empty
            || tillId == Guid.Empty || cashierId == Guid.Empty)
            return Result<ShiftSession>.Failure(Errors.Validation(
                "DaySessionId, StoreId, TillId and CashierId are required."));
        if (openingFloat < 0)
            return Result<ShiftSession>.Failure(Errors.Validation(
                "OpeningFloat cannot be negative."));
        return Result<ShiftSession>.Success(new ShiftSession
        {
            Id = Guid.NewGuid(), DaySessionId = daySessionId, StoreId = storeId,
            TillId = tillId, CashierId = cashierId, OpeningFloat = openingFloat,
            OpenedAt = DateTimeOffset.UtcNow,
        });
    }

    public Result Close(Guid closedBy, decimal? handoverCount, string? note)
    {
        if (Status != Open)
            return Result.Failure(Errors.Validation(
                $"Only an OPEN shift can be closed (current status: {Status})."));
        if (handoverCount is < 0)
            return Result.Failure(Errors.Validation(
                "HandoverCount cannot be negative."));
        Status = Closed; ClosedAt = DateTimeOffset.UtcNow;
        ClosedBy = closedBy; HandoverCount = handoverCount;
        HandoverNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return Result.Success();
    }
}

/// <summary>
/// One drawer cash movement (Slice 6, S-E5.5/S-E5.6): paid-in/out, petty,
/// supplier payment, drop/pickup/safe, cash refund and void cash-back.
/// SignedAmount is derived from the type — money into the drawer is
/// positive, money out negative — so expected cash is opening + cash
/// sales + Σ movements, with refunds/payouts/drops no longer invisible.
/// </summary>
public sealed class CashMovement : IAuditable
{
    public const string PaidIn = "PAID_IN";
    public const string PaidOut = "PAID_OUT";
    public const string Petty = "PETTY";
    public const string SupplierPayment = "SUPPLIER_PAYMENT";
    public const string Drop = "DROP";
    public const string Pickup = "PICKUP";
    public const string SafeDrop = "SAFE_DROP";
    public const string RefundCash = "REFUND_CASH";
    public const string VoidCashBack = "VOID_CASH_BACK";
    public const string ExchangeDifference = "EXCHANGE_DIFFERENCE";

    public static readonly string[] Types =
    {
        PaidIn, PaidOut, Petty, SupplierPayment, Drop, Pickup, SafeDrop,
        RefundCash, VoidCashBack, ExchangeDifference,
    };

    /// <summary>Types that take money out of the drawer.</summary>
    public static bool IsOutflow(string type) => type is PaidOut or Petty
        or SupplierPayment or Drop or SafeDrop or RefundCash or VoidCashBack;

    /// <summary>Types needing a manager approver above the payout
    /// threshold (config Pos:PayoutApprovalThreshold).</summary>
    public static bool NeedsApprovalAboveThreshold(string type) =>
        type is PaidOut or Petty or SupplierPayment;

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DaySessionId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid TillId { get; private set; }
    public Guid? ShiftId { get; private set; }
    public string MovementType { get; private set; } = PaidIn;
    public decimal Amount { get; private set; }
    public decimal SignedAmount { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? Reference { get; private set; }
    public Guid RecordedBy { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public string? DenominationCount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private CashMovement() { }

    public static Result<CashMovement> Create(Guid daySessionId, Guid storeId,
        Guid tillId, Guid? shiftId, string movementType, decimal amount,
        string reason, string? reference, Guid recordedBy, Guid? approvedBy,
        string? denominationCount)
    {
        var type = (movementType ?? string.Empty).Trim().ToUpperInvariant();
        if (!Types.Contains(type))
            return Result<CashMovement>.Failure(Errors.Validation(
                $"MovementType must be one of {string.Join(", ", Types)}."));
        if (daySessionId == Guid.Empty || storeId == Guid.Empty
            || tillId == Guid.Empty || recordedBy == Guid.Empty)
            return Result<CashMovement>.Failure(Errors.Validation(
                "DaySessionId, StoreId, TillId and the recording actor are required."));
        if (amount <= 0)
            return Result<CashMovement>.Failure(Errors.Validation(
                "Amount must be greater than zero."));
        if (string.IsNullOrWhiteSpace(reason))
            return Result<CashMovement>.Failure(Errors.Validation(
                "Every drawer movement needs a reason."));
        return Result<CashMovement>.Success(new CashMovement
        {
            Id = Guid.NewGuid(), DaySessionId = daySessionId, StoreId = storeId,
            TillId = tillId, ShiftId = shiftId, MovementType = type,
            Amount = amount,
            SignedAmount = IsOutflow(type) ? -amount : amount,
            Reason = reason.Trim(),
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            RecordedBy = recordedBy, ApprovedBy = approvedBy,
            DenominationCount = string.IsNullOrWhiteSpace(denominationCount)
                ? null : denominationCount,
        });
    }
}

/// <summary>
/// Immutable Z snapshot frozen at day close (Slice 6, S-E5.7): sequential
/// Z number per till, full breakdown JSON (tender/tax/cashier/void/
/// discount/refund/movements) captured at close so a late sync or void
/// can never drift the closed figure. X is the same breakdown computed
/// live without freezing or resetting.
/// </summary>
public sealed class DayCloseReport : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DaySessionId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid TillId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public long ZNumber { get; private set; }
    public string Snapshot { get; private set; } = "{}";
    public decimal ExpectedCash { get; private set; }
    public decimal ClosingCash { get; private set; }
    public decimal Variance { get; private set; }
    public Guid ClosedBy { get; private set; }
    public int PrintCount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DayCloseReport() { }

    public static DayCloseReport Create(Guid daySessionId, Guid storeId,
        Guid tillId, DateOnly businessDate, long zNumber, string snapshot,
        decimal expectedCash, decimal closingCash, Guid closedBy) => new()
    {
        Id = Guid.NewGuid(), DaySessionId = daySessionId, StoreId = storeId,
        TillId = tillId, BusinessDate = businessDate, ZNumber = zNumber,
        Snapshot = snapshot, ExpectedCash = expectedCash,
        ClosingCash = closingCash, Variance = closingCash - expectedCash,
        ClosedBy = closedBy,
    };

    public int RecordPrint() => ++PrintCount;
}

/// <summary>
/// Server invoice series counter (Slice 6, S-E2.7): one row per
/// store + financial year + series code; serials are allocated at sale
/// completion (never at draft), uniqueness is tenant+store+series+serial
/// on the sale, and the gap report reads allocated serials back.
/// Offline blocks are reserved from the same counter (block allocation
/// endpoint) so an offline till's numbers cannot collide online.
/// </summary>
public sealed class InvoiceSeries : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public string FinancialYear { get; private set; } = string.Empty;
    public string SeriesCode { get; private set; } = "INV";
    public long NextSerial { get; private set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private InvoiceSeries() { }

    public static InvoiceSeries Create(Guid storeId, string financialYear,
        string seriesCode) => new()
    {
        Id = Guid.NewGuid(), StoreId = storeId,
        FinancialYear = financialYear, SeriesCode = seriesCode, NextSerial = 1,
    };

    public long Allocate() => NextSerial++;

    /// <summary>Reserves a block for an offline till; returns the first
    /// serial of the block.</summary>
    public long AllocateBlock(int count)
    {
        var first = NextSerial;
        NextSerial += count;
        return first;
    }

    public string Format(long serial) =>
        $"{SeriesCode}/{FinancialYear}/{serial:D6}";

    /// <summary>Indian financial year (Apr–Mar) label, e.g. 2026-27.</summary>
    public static string FinancialYearFor(DateOnly date) =>
        date.Month >= 4
            ? $"{date.Year}-{(date.Year + 1) % 100:D2}"
            : $"{date.Year - 1}-{date.Year % 100:D2}";
}

/// <summary>
/// Retained line-void evidence (Slice 6, S-E2.10): removing a line from a
/// draft no longer erases it — item/qty/value/reason/actor/approver stay
/// queryable, so ring-take-cash-delete-line leaves a trail.
/// </summary>
public sealed class SaleLineVoid : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SaleId { get; private set; }
    public Guid SaleLineId { get; private set; }
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid VoidedBy { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private SaleLineVoid() { }

    public static SaleLineVoid Create(SaleLine line, string reason,
        Guid voidedBy, Guid? approvedBy) => new()
    {
        Id = Guid.NewGuid(), SaleId = line.SaleId, SaleLineId = line.Id,
        SkuId = line.SkuId, Qty = line.Qty, UnitPrice = line.UnitPrice,
        LineTotal = line.LineTotal,
        Reason = string.IsNullOrWhiteSpace(reason) ? "LINE_REMOVED" : reason.Trim(),
        VoidedBy = voidedBy, ApprovedBy = approvedBy,
    };
}
