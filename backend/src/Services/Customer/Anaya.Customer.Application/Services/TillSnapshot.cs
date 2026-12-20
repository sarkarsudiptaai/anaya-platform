using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;

namespace Anaya.Customer.Application.Services;

/// <summary>
/// Slice 10 Part B: builds the privacy-scoped device-pack snapshot for
/// one customer (phone/name/tier/points/udhaar/consent/status only —
/// no addresses, email or other PII beyond till need). POS upserts it
/// into the master pack CUSTOMER scope; balances are labelled stale by
/// pack version on the device.
/// </summary>
public static class TillSnapshot
{
    public static CustomerTillSnapshotChanged For(Guid tenantId,
        Domain.Customer customer, LoyaltyAccount? account,
        CustomerCreditAccount? credit, DateTimeOffset? at = null) =>
        new(tenantId, customer.Id, customer.Phone, customer.FullName,
            account?.Tier, account?.PointsBalance ?? 0,
            credit?.CreditLimit ?? 0m, credit?.BalanceDue ?? 0m,
            customer.MarketingConsent, customer.Status,
            at ?? DateTimeOffset.UtcNow,
            customer.MergedIntoCustomerId,
            customer.Status == Domain.Customer.Erased);
}
