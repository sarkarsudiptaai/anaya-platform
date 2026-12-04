using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One loyalty tier: a points threshold and the earn multiplier for accounts
/// at or above it. Tier names, minimum points and multipliers are TO CONFIRM
/// at the Phase 5 freeze (M01) — this entity only enforces the DDL shapes:
/// min_points is never negative, and the multiplier fits numeric(3,2)
/// (greater than zero, at most 9.99). The tier an account sits in is the one
/// with the greatest min_points not exceeding its balance; that rule lives in
/// the handler helper, which can see all tiers.
/// </summary>
public sealed class LoyaltyTier : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public int MinPoints { get; private set; }
    public decimal Multiplier { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private LoyaltyTier()
    {
    }

    private LoyaltyTier(string name, int minPoints, decimal multiplier)
    {
        Id = Guid.NewGuid();
        Name = name;
        MinPoints = minPoints;
        Multiplier = multiplier;
    }

    public static Result<LoyaltyTier> Create(string name, int minPoints, decimal multiplier)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<LoyaltyTier>.Failure(Errors.Validation("Name is required."));
        }

        if (minPoints < 0)
        {
            return Result<LoyaltyTier>.Failure(Errors.Validation(
                "MinPoints must not be negative."));
        }

        if (multiplier <= 0 || multiplier > 9.99m)
        {
            return Result<LoyaltyTier>.Failure(Errors.Validation(
                "Multiplier must be greater than zero and at most 9.99 (numeric(3,2))."));
        }

        return Result<LoyaltyTier>.Success(new LoyaltyTier(name.Trim(), minPoints, multiplier));
    }

    public Result Update(string name, int minPoints, decimal multiplier)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        if (minPoints < 0)
        {
            return Result.Failure(Errors.Validation("MinPoints must not be negative."));
        }

        if (multiplier <= 0 || multiplier > 9.99m)
        {
            return Result.Failure(Errors.Validation(
                "Multiplier must be greater than zero and at most 9.99 (numeric(3,2))."));
        }

        Name = name.Trim();
        MinPoints = minPoints;
        Multiplier = multiplier;
        return Result.Success();
    }
}
