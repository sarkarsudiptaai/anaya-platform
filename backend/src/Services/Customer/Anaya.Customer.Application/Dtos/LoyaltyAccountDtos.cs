using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record EarnPointsRequest(int Points, Guid? SaleId);

public sealed record RedeemPointsRequest(int Points, Guid? SaleId);

public sealed record AdjustPointsRequest(int PointsDelta, Guid? SaleId);

public sealed record ExpirePointsRequest(int Points, Guid? SaleId);

public sealed record LoyaltyAccountResponse(Guid Id, Guid CustomerId, int PointsBalance,
    string? Tier, DateTimeOffset EnrolledAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static LoyaltyAccountResponse From(LoyaltyAccount e) => new(e.Id, e.CustomerId,
        e.PointsBalance, e.Tier, e.EnrolledAt, e.CreatedAt, e.UpdatedAt, e.Version);
}
