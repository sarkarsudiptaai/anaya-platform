using Anaya.Customer.Application.Repositories;
using Anaya.Shared.Kernel;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// The one tier rule in the service, shared by every points command. The
/// DDL states tiers only as thresholds (min_points) and multipliers — it
/// names no algorithm — so the rule is the only one the schema implies: the
/// account sits in the tier with the greatest min_points not exceeding its
/// balance, or in no tier when no threshold is met. Tier names, minimum
/// points and multipliers are TO CONFIRM at the Phase 5 freeze (M01), so
/// the rule reads them from the tiers table rather than hard-coding any.
/// Changing a tier's threshold does NOT retroactively re-tier accounts;
/// tiers are recomputed on the next points change.
/// </summary>
internal static class LoyaltyHelpers
{
    public static async Task<string?> RecalculateTierAsync(
        ILoyaltyTierRepository tiers, int pointsBalance, CancellationToken ct)
    {
        var all = await tiers.ListAsync(null, new PaginationParams(1, 500), ct);
        var tier = all.Items
            .Where(t => t.MinPoints <= pointsBalance)
            .OrderByDescending(t => t.MinPoints)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .FirstOrDefault();
        return tier?.Name;
    }
}
