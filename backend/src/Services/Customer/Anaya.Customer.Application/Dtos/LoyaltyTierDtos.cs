using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record CreateLoyaltyTierRequest(string Name, int MinPoints, decimal Multiplier);

public sealed record UpdateLoyaltyTierRequest(string Name, int MinPoints, decimal Multiplier);

public sealed record LoyaltyTierResponse(Guid Id, string Name, int MinPoints,
    decimal Multiplier, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static LoyaltyTierResponse From(LoyaltyTier e) => new(e.Id, e.Name, e.MinPoints,
        e.Multiplier, e.CreatedAt, e.UpdatedAt, e.Version);
}
