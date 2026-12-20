using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// Slice 10 Part A (S-E13.4): a stored segment definition — tier, points
/// band, last-purchase recency — evaluated against customers/loyalty at
/// issuance/preview time. The definition is stored as typed columns (the
/// criteria), not opaque JSON, so evaluation is deterministic and testable.
/// Marketing consent is required by default (opt-out honoured).
/// </summary>
public sealed class CustomerSegment : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public string? Tier { get; private set; }
    public int? MinPoints { get; private set; }
    public int? MaxPoints { get; private set; }
    /// <summary>Last purchase within this many days (recency).</summary>
    public int? LastPurchaseWithinDays { get; private set; }
    /// <summary>No purchase for at least this many days (win-back);
    /// never-purchased customers match.</summary>
    public int? NoPurchaseForDays { get; private set; }
    public bool RequireMarketingConsent { get; private set; } = true;
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private CustomerSegment()
    {
    }

    public static Result<CustomerSegment> Create(string name, string? tier,
        int? minPoints, int? maxPoints, int? lastPurchaseWithinDays,
        int? noPurchaseForDays, bool requireMarketingConsent)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<CustomerSegment>.Failure(Errors.Validation("Name is required."));
        }

        if (minPoints is < 0 || maxPoints is < 0
            || (minPoints.HasValue && maxPoints.HasValue && minPoints > maxPoints))
        {
            return Result<CustomerSegment>.Failure(Errors.Validation(
                "Points band is invalid (min must not exceed max, neither negative)."));
        }

        if (lastPurchaseWithinDays is <= 0 || noPurchaseForDays is <= 0)
        {
            return Result<CustomerSegment>.Failure(Errors.Validation(
                "Last-purchase day criteria must be positive when given."));
        }

        return Result<CustomerSegment>.Success(new CustomerSegment
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            Tier = string.IsNullOrWhiteSpace(tier) ? null : tier.Trim(),
            MinPoints = minPoints,
            MaxPoints = maxPoints,
            LastPurchaseWithinDays = lastPurchaseWithinDays,
            NoPurchaseForDays = noPurchaseForDays,
            RequireMarketingConsent = requireMarketingConsent,
            IsActive = true,
        });
    }

    /// <summary>Deterministic membership test. Only ACTIVE customers match;
    /// consent and criteria are all AND-ed.</summary>
    public bool Matches(Customer customer, LoyaltyAccount? account, DateTimeOffset now)
    {
        if (!IsActive || customer.Status != Customer.Active)
        {
            return false;
        }

        if (RequireMarketingConsent && !customer.MarketingConsent)
        {
            return false;
        }

        var points = account?.PointsBalance ?? 0;
        if (Tier is not null
            && !string.Equals(account?.Tier, Tier, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MinPoints.HasValue && points < MinPoints.Value)
        {
            return false;
        }

        if (MaxPoints.HasValue && points > MaxPoints.Value)
        {
            return false;
        }

        if (LastPurchaseWithinDays.HasValue
            && (customer.LastPurchaseAt is null
                || customer.LastPurchaseAt < now.AddDays(-LastPurchaseWithinDays.Value)))
        {
            return false;
        }

        if (NoPurchaseForDays.HasValue
            && customer.LastPurchaseAt is not null
            && customer.LastPurchaseAt > now.AddDays(-NoPurchaseForDays.Value))
        {
            return false;
        }

        return true;
    }
}

/// <summary>
/// A coupon campaign targeted at a segment. Issuance creates one
/// single-use coupon per segment member (consent honoured); no
/// notification is sent — <see cref="NotificationIntent"/> records the
/// placeholder intent only until a messaging vendor is frozen
/// (Integration, Slice 14). Gift cards are NOT here: no existing structure
/// supports them, deferred to Finance (Slice 12) — see BUILD_NOTES.
/// </summary>
public sealed class Campaign : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Active = "ACTIVE";
    public const string Ended = "ENDED";
    public const string Flat = "FLAT";
    public const string Percent = "PERCENT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public Guid SegmentId { get; private set; }
    public string Status { get; private set; } = Draft;
    public string CouponValueType { get; private set; } = Flat;
    public decimal CouponValue { get; private set; }
    public decimal MinBillAmount { get; private set; }
    public decimal? MaxDiscount { get; private set; }
    public int CouponValidityDays { get; private set; }
    public string CodePrefix { get; private set; } = "CPN";
    public string NotificationIntent { get; private set; } = "NOT_SENT_PLACEHOLDER";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private Campaign()
    {
    }

    public static Result<Campaign> Create(string name, Guid segmentId,
        string couponValueType, decimal couponValue, decimal minBillAmount,
        decimal? maxDiscount, int couponValidityDays, string? codePrefix)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Campaign>.Failure(Errors.Validation("Name is required."));
        }

        if (segmentId == Guid.Empty)
        {
            return Result<Campaign>.Failure(Errors.Validation("SegmentId is required."));
        }

        if (couponValueType is not (Flat or Percent))
        {
            return Result<Campaign>.Failure(Errors.Validation(
                "CouponValueType must be FLAT or PERCENT."));
        }

        if (couponValue <= 0 || (couponValueType == Percent && couponValue > 100))
        {
            return Result<Campaign>.Failure(Errors.Validation(
                "CouponValue must be positive (and at most 100 for PERCENT)."));
        }

        if (minBillAmount < 0 || maxDiscount is <= 0 || couponValidityDays <= 0)
        {
            return Result<Campaign>.Failure(Errors.Validation(
                "MinBillAmount/MaxDiscount/CouponValidityDays are invalid."));
        }

        return Result<Campaign>.Success(new Campaign
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            SegmentId = segmentId,
            Status = Draft,
            CouponValueType = couponValueType,
            CouponValue = couponValue,
            MinBillAmount = minBillAmount,
            MaxDiscount = maxDiscount,
            CouponValidityDays = couponValidityDays,
            CodePrefix = string.IsNullOrWhiteSpace(codePrefix)
                ? "CPN"
                : codePrefix.Trim().ToUpperInvariant(),
        });
    }

    public Result Activate()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT campaign can activate (is {Status})."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result End()
    {
        if (Status == Ended)
        {
            return Result.Failure(Errors.Validation("Campaign is already ENDED."));
        }

        Status = Ended;
        return Result.Success();
    }
}

/// <summary>
/// One issued coupon: unique code per tenant, single-use, validity window,
/// value snapshot from its campaign, redemption linkage (sale + discount
/// given). Redeemed coupons restore to ISSUED if their sale is voided and
/// they are still in validity, else EXPIRED.
/// </summary>
public sealed class Coupon : IAuditable
{
    public const string Issued = "ISSUED";
    public const string Redeemed = "REDEEMED";
    public const string Expired = "EXPIRED";
    public const string Void = "VOID";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CampaignId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string ValueType { get; private set; } = Campaign.Flat;
    public decimal Value { get; private set; }
    public decimal MinBillAmount { get; private set; }
    public decimal? MaxDiscount { get; private set; }
    public string Status { get; private set; } = Issued;
    public DateTimeOffset ValidFrom { get; private set; }
    public DateTimeOffset ValidUntil { get; private set; }
    public DateTimeOffset? RedeemedAt { get; private set; }
    public Guid? RedeemedSaleId { get; private set; }
    public decimal? DiscountAmount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private Coupon()
    {
    }

    public static Result<Coupon> Issue(Guid campaignId, Guid customerId, string code,
        string valueType, decimal value, decimal minBillAmount, decimal? maxDiscount,
        DateTimeOffset validFrom, DateTimeOffset validUntil)
    {
        if (campaignId == Guid.Empty || customerId == Guid.Empty
            || string.IsNullOrWhiteSpace(code))
        {
            return Result<Coupon>.Failure(Errors.Validation(
                "CampaignId, CustomerId and Code are required."));
        }

        if (validUntil <= validFrom)
        {
            return Result<Coupon>.Failure(Errors.Validation(
                "Coupon validity window is empty."));
        }

        return Result<Coupon>.Success(new Coupon
        {
            Id = Guid.NewGuid(),
            CampaignId = campaignId,
            CustomerId = customerId,
            Code = code.Trim().ToUpperInvariant(),
            ValueType = valueType,
            Value = value,
            MinBillAmount = minBillAmount,
            MaxDiscount = maxDiscount,
            Status = Issued,
            ValidFrom = validFrom,
            ValidUntil = validUntil,
        });
    }

    /// <summary>Discount for a bill, or a failure naming why the coupon
    /// cannot be used. Pure check — no mutation (till validation).</summary>
    public Result<decimal> ValidateFor(decimal billAmount, Guid? customerId,
        DateTimeOffset now)
    {
        if (Status != Issued)
        {
            return Result<decimal>.Failure(Errors.Validation(
                $"Coupon {Code} is {Status}, not ISSUED."));
        }

        if (now < ValidFrom || now > ValidUntil)
        {
            return Result<decimal>.Failure(Errors.Validation(
                $"Coupon {Code} is outside its validity window."));
        }

        if (customerId.HasValue && customerId.Value != CustomerId)
        {
            return Result<decimal>.Failure(Errors.Validation(
                $"Coupon {Code} belongs to a different customer."));
        }

        if (billAmount < MinBillAmount)
        {
            return Result<decimal>.Failure(Errors.Validation(
                $"Coupon {Code} needs a bill of at least {MinBillAmount}."));
        }

        var discount = ValueType == Campaign.Percent
            ? Math.Round(billAmount * Value / 100m, 2, MidpointRounding.AwayFromZero)
            : Value;
        if (MaxDiscount.HasValue)
        {
            discount = Math.Min(discount, MaxDiscount.Value);
        }

        discount = Math.Min(discount, billAmount);
        return Result<decimal>.Success(discount);
    }

    public Result<decimal> Redeem(decimal billAmount, Guid? customerId, Guid? saleId,
        DateTimeOffset now)
    {
        var valid = ValidateFor(billAmount, customerId, now);
        if (valid.IsFailure)
        {
            return valid;
        }

        Status = Redeemed;
        RedeemedAt = now;
        RedeemedSaleId = saleId;
        DiscountAmount = valid.Value;
        return valid;
    }

    /// <summary>Sale voided: back to ISSUED if still in validity, else
    /// EXPIRED. Linkage cleared; the redemption event history stands.</summary>
    public Result RestoreAfterVoid(DateTimeOffset now)
    {
        if (Status != Redeemed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a REDEEMED coupon restores (is {Status})."));
        }

        Status = now <= ValidUntil ? Issued : Expired;
        RedeemedAt = null;
        RedeemedSaleId = null;
        DiscountAmount = null;
        return Result.Success();
    }

    /// <summary>Merge: issued coupons follow the person to the survivor.</summary>
    public void ReassignTo(Guid customerId) => CustomerId = customerId;

    public Result VoidCoupon()
    {
        if (Status == Redeemed)
        {
            return Result.Failure(Errors.Validation(
                "A REDEEMED coupon cannot be voided."));
        }

        Status = Void;
        return Result.Success();
    }
}
