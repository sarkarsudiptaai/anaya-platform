using Anaya.Orders.Domain;

namespace Anaya.Orders.Application.Repositories;

public interface IChannelRepository : IRepository<Channel>
{
}

public interface IB2bCustomerRepository : IRepository<B2bCustomer>
{
}

public interface IOrderRepository : IRepository<Order>
{
}

public interface IOrderLineRepository : IRepository<OrderLine>
{
}

public interface ICreditCheckRepository : IRepository<CreditCheck>
{
}

public interface IFulfilmentRepository : IRepository<Fulfilment>
{
}

public interface IFulfilmentLineRepository : IRepository<FulfilmentLine>
{
}

public interface IDeliveryRepository : IRepository<Delivery>
{
}

// Slice 9 (E7) aggregates.
public interface IDeliverySlotRepository : IRepository<DeliverySlot> { }
public interface IServiceableAreaRepository : IRepository<ServiceableArea> { }
public interface IDeliveryChargeRuleRepository : IRepository<DeliveryChargeRule> { }
public interface IOrderInvoiceRepository : IRepository<OrderInvoice> { }
public interface IOrderInvoiceLineRepository : IRepository<OrderInvoiceLine> { }
public interface IDispatchDocumentRepository : IRepository<DispatchDocument> { }
public interface IDeliveryLineRepository : IRepository<DeliveryLine> { }
public interface ICodCollectionRepository : IRepository<CodCollection> { }
public interface ICourierSettlementRepository : IRepository<CourierSettlement> { }
public interface ICourierSettlementLineRepository : IRepository<CourierSettlementLine> { }
public interface IPickupRequestRepository : IRepository<PickupRequest> { }
public interface INotificationLogRepository : IRepository<NotificationLog> { }
public interface IChannelOrderImportRepository : IRepository<ChannelOrderImport> { }
public interface IOrderLineSubstitutionRepository : IRepository<OrderLineSubstitution> { }
