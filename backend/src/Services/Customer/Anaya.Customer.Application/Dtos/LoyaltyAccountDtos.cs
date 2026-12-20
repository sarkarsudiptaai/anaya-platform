using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

/// <summary>Slice 10 Part A (S-E13.6): every points mutation accepts an
/// idempotency key — a replay is a no-op returning the account as the
/// original left it (current state), never a second posting.</summary>
public sealed record EarnPointsRequest(int Points, Guid? SaleId,
    string? IdempotencyKey = null, string? Reason = null);

public sealed record RedeemPointsRequest(int Points, Guid? SaleId,
    string? IdempotencyKey = null, string? Reason = null);

public sealed record AdjustPointsRequest(int PointsDelta, Guid? SaleId,
    string? IdempotencyKey = null, string? Reason = null);

public sealed record ExpirePointsRequest(int Points, Guid? SaleId,
    string? IdempotencyKey = null, string? Reason = null);

public sealed record LoyaltyAccountResponse(Guid Id, Guid CustomerId, int PointsBalance,
    string? Tier, DateTimeOffset EnrolledAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    int PointsDebt = 0, int LifetimeEarned = 0)
{
    public static LoyaltyAccountResponse From(LoyaltyAccount e) => new(e.Id, e.CustomerId,
        e.PointsBalance, e.Tier, e.EnrolledAt, e.CreatedAt, e.UpdatedAt, e.Version,
        e.PointsDebt, e.LifetimeEarned);
}

/// <summary>Loyalty liability for Finance (Slice 12): outstanding points
/// and rupee value at the configured point value.</summary>
public sealed record LoyaltyLiabilityResponse(long OutstandingPoints, long PointsDebt,
    decimal PointValueRupees, decimal LiabilityRupees, int AccountCount,
    DateTimeOffset AsOf);

public sealed record ExpireDuePointsResponse(int AccountsTouched, int PointsExpired,
    LoyaltyLiabilityResponse Liability);
