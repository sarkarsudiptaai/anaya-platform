using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One loyalty account per customer, holding the points balance. The balance
/// never goes below zero — every mutation that would take it negative fails.
/// <see cref="Tier"/> is denormalised text, recomputed by the handler after
/// every points change from the tier thresholds (the tier with the greatest
/// <c>min_points</c> not exceeding the balance, or null when no tier is met);
/// it is not a foreign key, so deleting a tier does not cascade here.
/// </summary>
public sealed class LoyaltyAccount : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public int PointsBalance { get; private set; }
    public string? Tier { get; private set; }
    public DateTimeOffset EnrolledAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private LoyaltyAccount()
    {
    }

    private LoyaltyAccount(Guid customerId)
    {
        Id = Guid.NewGuid();
        CustomerId = customerId;
        PointsBalance = 0;
        Tier = null;
        EnrolledAt = DateTimeOffset.UtcNow;
    }

    public static Result<LoyaltyAccount> Create(Guid customerId)
    {
        if (customerId == Guid.Empty)
        {
            return Result<LoyaltyAccount>.Failure(Errors.Validation("CustomerId is required."));
        }

        return Result<LoyaltyAccount>.Success(new LoyaltyAccount(customerId));
    }

    /// <summary>Adds earned points. Points must be positive.</summary>
    public Result EarnPoints(int points)
    {
        if (points <= 0)
        {
            return Result.Failure(Errors.Validation("Points to earn must be positive."));
        }

        PointsBalance += points;
        return Result.Success();
    }

    /// <summary>Redeems points. The balance never goes below zero.</summary>
    public Result RedeemPoints(int points)
    {
        if (points <= 0)
        {
            return Result.Failure(Errors.Validation("Points to redeem must be positive."));
        }

        if (PointsBalance - points < 0)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot redeem {points} points: balance is {PointsBalance}."));
        }

        PointsBalance -= points;
        return Result.Success();
    }

    /// <summary>
    /// Applies a signed adjustment (expiry is an adjustment with a negative
    /// delta). The delta must not be zero and the balance never goes below
    /// zero.
    /// </summary>
    public Result AdjustPoints(int pointsDelta)
    {
        if (pointsDelta == 0)
        {
            return Result.Failure(Errors.Validation("PointsDelta must not be zero."));
        }

        if (PointsBalance + pointsDelta < 0)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot adjust by {pointsDelta} points: balance is {PointsBalance}."));
        }

        PointsBalance += pointsDelta;
        return Result.Success();
    }

    /// <summary>
    /// Sets the tier text after the handler recomputes it from the tier
    /// thresholds. This method only stores the result; the threshold rule
    /// lives in the handler helper, which can see the tiers.
    /// </summary>
    public Result SetTier(string? tier)
    {
        Tier = string.IsNullOrWhiteSpace(tier) ? null : tier.Trim();
        return Result.Success();
    }
}
