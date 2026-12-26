using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// One payment method used on a sale. Status lifecycle: AUTHORISED →
/// CAPTURED or FAILED; CAPTURED → REFUNDED; FAILED and REFUNDED are
/// terminal. Only AUTHORISED and CAPTURED payments count toward covering the
/// sale total at completion — a FAILED payment never did, and a REFUNDED one
/// has been given back.
/// </summary>
public sealed class SalePayment : IAuditable
{
    public const string Cash = "CASH";
    public const string Upi = "UPI";
    public const string Card = "CARD";
    public const string Voucher = "VOUCHER";
    public const string Credit = "CREDIT";
    // Slice 10 Part B till tenders: loyalty points redeemed and a
    // single-use campaign coupon, both validated/redeemed against the
    // Customer service at completion (reference = points claim / coupon
    // code). Gift cards stay Finance Slice 12 — VOUCHER remains the
    // generic voucher tender, no gift-card ledger invented here.
    public const string Points = "POINTS";
    public const string Coupon = "COUPON";
    // Slice A: gift-card tender (Finance subledger, Slice 12). Reference
    // is the card code; balance/expiry validated by Finance redeem, and
    // the tender captures only after that redeem succeeds (POINTS pattern).
    public const string GiftCard = "GIFT_CARD";

    public const string Authorised = "AUTHORISED";
    public const string Captured = "CAPTURED";
    public const string Failed = "FAILED";
    public const string Refunded = "REFUNDED";

    public static readonly string[] Methods = { Cash, Upi, Card, Voucher, Credit, Points, Coupon, GiftCard };
    public static readonly string[] Statuses = { Authorised, Captured, Failed, Refunded };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SaleId { get; private set; }
    public string Method { get; private set; } = Cash;
    public decimal Amount { get; private set; }
    public string? Reference { get; private set; }
    public string Status { get; private set; } = Authorised;
    /// <summary>CREDIT due date (S-E2.9); null for other tenders.</summary>
    public DateOnly? DueDate { get; private set; }
    public DateTimeOffset? AuthorisedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SalePayment()
    {
    }

    private SalePayment(Guid saleId, string method, decimal amount, string? reference,
        string status)
    {
        Id = Guid.NewGuid();
        SaleId = saleId;
        Method = method;
        Amount = amount;
        Reference = reference;
        Status = status;
    }

    public static Result<SalePayment> Create(Guid saleId, string method, decimal amount,
        string? reference, string? status)
    {
        if (saleId == Guid.Empty)
        {
            return Result<SalePayment>.Failure(Errors.Validation("SaleId is required."));
        }

        if (string.IsNullOrWhiteSpace(method) || !Methods.Contains(method.Trim().ToUpperInvariant()))
        {
            return Result<SalePayment>.Failure(Errors.Validation(
                "Method must be CASH, UPI, CARD, VOUCHER, CREDIT, POINTS, COUPON or GIFT_CARD."));
        }

        if (amount <= 0)
        {
            return Result<SalePayment>.Failure(Errors.Validation(
                "Amount must be greater than zero."));
        }

        var resolvedStatus = string.IsNullOrWhiteSpace(status)
            ? Authorised
            : status.Trim().ToUpperInvariant();
        if (!Statuses.Contains(resolvedStatus))
        {
            return Result<SalePayment>.Failure(Errors.Validation(
                "Status must be AUTHORISED, CAPTURED, FAILED or REFUNDED."));
        }

        return Result<SalePayment>.Success(new SalePayment(saleId,
            method.Trim().ToUpperInvariant(), amount,
            string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(), resolvedStatus)
        { AuthorisedAt = DateTimeOffset.UtcNow });
    }

    /// <summary>Whether this payment counts toward covering the sale total.</summary>
    public static bool CountsTowardTotal(string status) =>
        status is Authorised or Captured;

    public void SetDueDate(DateOnly? dueDate) => DueDate = dueDate;

    /// <summary>Tenders that only exist against an identified customer
    /// (Slice 10 Part B): udhaar credit, points redeem, coupon redeem.
    /// Fail-closed — never against a walk-in sale.</summary>
    public static bool RequiresCustomer(string method) =>
        method is Credit or Points or Coupon;

    /// <summary>Electronic tenders must be captured before completion
    /// (S-E2.8); cash AUTHORISED is the till's own money and captures at
    /// completion.</summary>
    public bool NeedsCaptureBeforeComplete =>
        Method != Cash && Status == Authorised;

    public Result ChangeStatus(string newStatus)
    {
        var resolved = newStatus.Trim().ToUpperInvariant();
        if (!Statuses.Contains(resolved))
        {
            return Result.Failure(Errors.Validation(
                "Status must be AUTHORISED, CAPTURED, FAILED or REFUNDED."));
        }

        var allowed = Status switch
        {
            Authorised => resolved is Captured or Failed,
            Captured => resolved is Refunded,
            _ => false,
        };

        if (!allowed)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} payment cannot move to {resolved}."));
        }

        Status = resolved;
        return Result.Success();
    }
}
