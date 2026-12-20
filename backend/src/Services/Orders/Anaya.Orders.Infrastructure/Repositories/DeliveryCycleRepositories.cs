using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

// Slice 9 (E7) aggregate repositories — same EfRepository base as the rest.
public sealed class DeliverySlotRepository : EfRepository<DeliverySlot>, IDeliverySlotRepository
{ public DeliverySlotRepository(OrdersDbContext db) : base(db) { } }
public sealed class ServiceableAreaRepository : EfRepository<ServiceableArea>, IServiceableAreaRepository
{ public ServiceableAreaRepository(OrdersDbContext db) : base(db) { } }
public sealed class DeliveryChargeRuleRepository : EfRepository<DeliveryChargeRule>, IDeliveryChargeRuleRepository
{ public DeliveryChargeRuleRepository(OrdersDbContext db) : base(db) { } }
public sealed class OrderInvoiceRepository : EfRepository<OrderInvoice>, IOrderInvoiceRepository
{ public OrderInvoiceRepository(OrdersDbContext db) : base(db) { } }
public sealed class OrderInvoiceLineRepository : EfRepository<OrderInvoiceLine>, IOrderInvoiceLineRepository
{ public OrderInvoiceLineRepository(OrdersDbContext db) : base(db) { } }
public sealed class DispatchDocumentRepository : EfRepository<DispatchDocument>, IDispatchDocumentRepository
{ public DispatchDocumentRepository(OrdersDbContext db) : base(db) { } }
public sealed class DeliveryLineRepository : EfRepository<DeliveryLine>, IDeliveryLineRepository
{ public DeliveryLineRepository(OrdersDbContext db) : base(db) { } }
public sealed class CodCollectionRepository : EfRepository<CodCollection>, ICodCollectionRepository
{ public CodCollectionRepository(OrdersDbContext db) : base(db) { } }
public sealed class CourierSettlementRepository : EfRepository<CourierSettlement>, ICourierSettlementRepository
{ public CourierSettlementRepository(OrdersDbContext db) : base(db) { } }
public sealed class CourierSettlementLineRepository : EfRepository<CourierSettlementLine>, ICourierSettlementLineRepository
{ public CourierSettlementLineRepository(OrdersDbContext db) : base(db) { } }
public sealed class PickupRequestRepository : EfRepository<PickupRequest>, IPickupRequestRepository
{ public PickupRequestRepository(OrdersDbContext db) : base(db) { } }
public sealed class NotificationLogRepository : EfRepository<NotificationLog>, INotificationLogRepository
{ public NotificationLogRepository(OrdersDbContext db) : base(db) { } }
public sealed class ChannelOrderImportRepository : EfRepository<ChannelOrderImport>, IChannelOrderImportRepository
{ public ChannelOrderImportRepository(OrdersDbContext db) : base(db) { } }
public sealed class OrderLineSubstitutionRepository : EfRepository<OrderLineSubstitution>, IOrderLineSubstitutionRepository
{ public OrderLineSubstitutionRepository(OrdersDbContext db) : base(db) { } }
