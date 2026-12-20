using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One loyalty account per customer, holding the points balance. The balance
/// never goes below zero. Slice 10 Part A adds <see cref="PointsDebt"/>:
/// when a void/refund clawback exceeds the balance (points already spent),
/// the shortfall is recorded as debt — a negative-adjustment-pending —
/// never silently dropped; future earns offset the debt before crediting
/// the balance. <see cref="Tier"/> is denormalised text recomputed by the
/// handler after every points change. Version is the EF concurrency token
/// (double-spend guard on redeem).
/// </summary>
public sealed class LoyaltyAccount : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public int PointsBalance { get; private set; }
    public int PointsDebt { get; private set; }
    public int LifetimeEarned { get; private set; }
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
        PointsDebt = 0;
        LifetimeEarned = 0;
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

    /// <summary>
    /// Credits earned points: outstanding debt is offset first, only the
    /// remainder reaches the balance (and a points lot). Returns
    /// (creditedToBalance, debtOffset).
    /// </summary>
    public Result<(int Credited, int DebtOffset)> EarnPoints(int points)
    {
        if (points <= 0)
        {
            return Result<(int, int)>.Failure(Errors.Validation("Points to earn must be positive."));
        }

        var offset = Math.Min(PointsDebt, points);
        PointsDebt -= offset;
        var credited = points - offset;
        PointsBalance += credited;
        LifetimeEarned += points;
        return Result<(int, int)>.Success((credited, offset));
    }

    /// <summary>Credits points without debt offset (redeem reversal, merge-in
    /// of an already-net balance). Caller records the transaction.</summary>
    public Result CreditPoints(int points)
    {
        if (points < 0)
        {
            return Result.Failure(Errors.Validation("Points to credit must not be negative."));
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
    /// Clawback on void/refund: deduct what the balance holds, record the
    /// rest as debt. Returns (deducted, shortfall). Never below zero,
    /// shortfall never silent.
    /// </summary>
    public Result<(int Deducted, int Shortfall)> ClawbackPoints(int points)
    {
        if (points <= 0)
        {
            return Result<(int, int)>.Failure(Errors.Validation(
                "Points to claw back must be positive."));
        }

        var deducted = Math.Min(PointsBalance, points);
        PointsBalance -= deducted;
        var shortfall = points - deducted;
        PointsDebt += shortfall;
        return Result<(int, int)>.Success((deducted, shortfall));
    }

    /// <summary>Applies a signed manual adjustment. The delta must not be
    /// zero and the balance never goes below zero (manual adjustments do
    /// not create debt — only clawbacks do).</summary>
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

    /// <summary>Merge: absorb the loser's balance and debt (points never
    /// lost, debt never forgiven silently). Loser is zeroed by
    /// <see cref="ZeroForMerge"/>.</summary>
    public Result AbsorbMerge(int balanceIn, int debtIn)
    {
        if (balanceIn < 0 || debtIn < 0)
        {
            return Result.Failure(Errors.Validation("Merge amounts must not be negative."));
        }

        PointsBalance += balanceIn;
        PointsDebt += debtIn;
        return Result.Success();
    }

    public (int Balance, int Debt) ZeroForMerge()
    {
        var moved = (PointsBalance, PointsDebt);
        PointsBalance = 0;
        PointsDebt = 0;
        Tier = null;
        return moved;
    }

    public Result SetTier(string? tier)
    {
        Tier = string.IsNullOrWhiteSpace(tier) ? null : tier.Trim();
        return Result.Success();
    }
}
