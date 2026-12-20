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
    DbSet<DeliverySlot> DeliverySlots { get; }
    DbSet<ServiceableArea> ServiceableAreas { get; }
    DbSet<DeliveryChargeRule> DeliveryChargeRules { get; }
    DbSet<OrderInvoice> OrderInvoices { get; }
    DbSet<OrderInvoiceLine> OrderInvoiceLines { get; }
    DbSet<DispatchDocument> DispatchDocuments { get; }
    DbSet<DeliveryLine> DeliveryLines { get; }
    DbSet<CodCollection> CodCollections { get; }
    DbSet<CourierSettlement> CourierSettlements { get; }
    DbSet<CourierSettlementLine> CourierSettlementLines { get; }
    DbSet<PickupRequest> PickupRequests { get; }
    DbSet<NotificationLog> NotificationLogs { get; }
    DbSet<ChannelOrderImport> ChannelOrderImports { get; }
    DbSet<OrderLineSubstitution> OrderLineSubstitutions { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
