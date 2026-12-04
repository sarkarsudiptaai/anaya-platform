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
