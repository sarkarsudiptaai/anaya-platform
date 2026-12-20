using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

// Slice 10 Part A DTOs: campaigns/segments/coupons, udhaar credit, privacy.

public sealed record CreateSegmentRequest(string Name, string? Tier = null,
    int? MinPoints = null, int? MaxPoints = null,
    int? LastPurchaseWithinDays = null, int? NoPurchaseForDays = null,
    bool RequireMarketingConsent = true);

public sealed record SegmentResponse(Guid Id, string Name, string? Tier,
    int? MinPoints, int? MaxPoints, int? LastPurchaseWithinDays,
    int? NoPurchaseForDays, bool RequireMarketingConsent, bool IsActive,
    DateTimeOffset CreatedAt, int Version)
{
    public static SegmentResponse From(CustomerSegment e) => new(e.Id, e.Name, e.Tier,
        e.MinPoints, e.MaxPoints, e.LastPurchaseWithinDays, e.NoPurchaseForDays,
        e.RequireMarketingConsent, e.IsActive, e.CreatedAt, e.Version);
}

public sealed record SegmentMembersResponse(Guid SegmentId, int MemberCount,
    IReadOnlyList<CustomerResponse> Members);

public sealed record CreateCampaignRequest(string Name, Guid SegmentId,
    string CouponValueType, decimal CouponValue, decimal MinBillAmount = 0,
    decimal? MaxDiscount = null, int CouponValidityDays = 30,
    string? CodePrefix = null);

public sealed record CampaignResponse(Guid Id, string Name, Guid SegmentId, string Status,
    string CouponValueType, decimal CouponValue, decimal MinBillAmount,
    decimal? MaxDiscount, int CouponValidityDays, string CodePrefix,
    string NotificationIntent, DateTimeOffset CreatedAt, int Version)
{
    public static CampaignResponse From(Campaign e) => new(e.Id, e.Name, e.SegmentId,
        e.Status, e.CouponValueType, e.CouponValue, e.MinBillAmount, e.MaxDiscount,
        e.CouponValidityDays, e.CodePrefix, e.NotificationIntent, e.CreatedAt, e.Version);
}

public sealed record IssueCouponsResponse(Guid CampaignId, int Issued, int AlreadyIssued,
    int SegmentMembers, string NotificationIntent);

public sealed record CouponResponse(Guid Id, Guid CampaignId, Guid CustomerId, string Code,
    string ValueType, decimal Value, decimal MinBillAmount, decimal? MaxDiscount,
    string Status, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil,
    DateTimeOffset? RedeemedAt, Guid? RedeemedSaleId, decimal? DiscountAmount)
{
    public static CouponResponse From(Coupon e) => new(e.Id, e.CampaignId, e.CustomerId,
        e.Code, e.ValueType, e.Value, e.MinBillAmount, e.MaxDiscount, e.Status,
        e.ValidFrom, e.ValidUntil, e.RedeemedAt, e.RedeemedSaleId, e.DiscountAmount);
}

/// <summary>Till coupon check/redemption. CustomerId, when given, must own
/// the coupon (fail-closed for unknown/mismatched customer).</summary>
public sealed record CouponUseRequest(string Code, decimal BillAmount,
    Guid? CustomerId = null, Guid? SaleId = null);

public sealed record CouponValidationResponse(string Code, bool Valid,
    decimal DiscountAmount, Guid CustomerId, string? Reason);

public sealed record SetCreditLimitRequest(decimal CreditLimit, string? Reason = null);

public sealed record CreditDebitRequest(decimal Amount, Guid? SaleId = null,
    int? DueDays = null, string? IdempotencyKey = null, string? Reason = null);

public sealed record CreditRepayRequest(decimal Amount,
    string? IdempotencyKey = null, string? Reason = null);

public sealed record CreditAccountResponse(Guid Id, Guid CustomerId, decimal CreditLimit,
    decimal BalanceDue, decimal AvailableCredit, string Status,
    DateTimeOffset? LastDebitAt, DateTimeOffset? LastPaymentAt, int Version)
{
    public static CreditAccountResponse From(CustomerCreditAccount e) => new(e.Id,
        e.CustomerId, e.CreditLimit, e.BalanceDue, e.AvailableCredit, e.Status,
        e.LastDebitAt, e.LastPaymentAt, e.Version);
}

public sealed record CreditTransactionResponse(Guid Id, Guid CreditAccountId,
    Guid CustomerId, Guid? SaleId, string TxnType, decimal Amount,
    decimal RemainingAmount, decimal BalanceAfter, DateOnly? DueDate,
    DateTimeOffset CreatedAt)
{
    public static CreditTransactionResponse From(CustomerCreditTransaction e) => new(
        e.Id, e.CreditAccountId, e.CustomerId, e.SaleId, e.TxnType, e.Amount,
        e.RemainingAmount, e.BalanceAfter, e.DueDate, e.CreatedAt);
}

/// <summary>Udhaar ageing buckets by due date of open (unallocated) debits:
/// not-yet-due, then overdue 1–30 / 31–60 / 61–90 / 90+ days.</summary>
public sealed record CreditAgeingResponse(Guid CustomerId, decimal BalanceDue,
    decimal NotYetDue, decimal Overdue1To30, decimal Overdue31To60,
    decimal Overdue61To90, decimal Overdue90Plus, DateOnly AsOf);

/// <summary>Slice 10 Part B till summary: everything the till picker
/// shows for one identified customer in one call — identity, points
/// balance/tier + point value, udhaar limit/balance/available, consent.
/// Null loyalty/credit = not enrolled / no udhaar account (fail-closed
/// at tender time, never invented zeros presented as an account).</summary>
public sealed record CustomerTillSummaryResponse(CustomerResponse Customer,
    LoyaltyAccountResponse? LoyaltyAccount, decimal PointValueRupees,
    CreditAccountResponse? CreditAccount);

public sealed record TillSyncRepublishResponse(int CustomersPublished,
    int TombstonesPublished, DateTimeOffset PublishedAt);

/// <summary>Privacy export: everything Customer holds about one customer.
/// Financial/loyalty ledger rows are included; after erase they remain but
/// de-identified (name ERASED, phone null).</summary>
public sealed record CustomerExportResponse(CustomerResponse Customer,
    IReadOnlyList<CustomerAddressResponse> Addresses,
    LoyaltyAccountResponse? LoyaltyAccount,
    IReadOnlyList<LoyaltyTransactionResponse> LoyaltyTransactions,
    CreditAccountResponse? CreditAccount,
    IReadOnlyList<CreditTransactionResponse> CreditTransactions,
    IReadOnlyList<CouponResponse> Coupons,
    DateTimeOffset ExportedAt);
