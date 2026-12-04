using Anaya.Orders.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application;

/// <summary>
/// The slice of the Orders DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>OrdersDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IOrdersDbContext
{
    DbSet<Channel> Channels { get; }
    DbSet<B2bCustomer> B2bCustomers { get; }
    DbSet<Order> Orders { get; }
    DbSet<OrderLine> OrderLines { get; }
    DbSet<CreditCheck> CreditChecks { get; }
    DbSet<Fulfilment> Fulfilments { get; }
    DbSet<FulfilmentLine> FulfilmentLines { get; }
    DbSet<Delivery> Deliveries { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
