using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application;

/// <summary>
/// The slice of the Customer DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>CustomerDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface ICustomerDbContext
{
    DbSet<Domain.Customer> Customers { get; }
    DbSet<LoyaltyAccount> LoyaltyAccounts { get; }
    DbSet<LoyaltyTransaction> LoyaltyTransactions { get; }
    DbSet<LoyaltyTier> LoyaltyTiers { get; }
    DbSet<CustomerAddress> CustomerAddresses { get; }
    DbSet<LoyaltyPointsLot> LoyaltyPointsLots { get; }
    DbSet<CustomerSegment> CustomerSegments { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<Coupon> Coupons { get; }
    DbSet<CustomerCreditAccount> CustomerCreditAccounts { get; }
    DbSet<CustomerCreditTransaction> CustomerCreditTransactions { get; }
    DbSet<CustomerAuditLog> CustomerAuditLogs { get; }
    DbSet<StorefrontOtpChallenge> StorefrontOtpChallenges { get; }
    DbSet<StorefrontRefreshSession> StorefrontRefreshSessions { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
