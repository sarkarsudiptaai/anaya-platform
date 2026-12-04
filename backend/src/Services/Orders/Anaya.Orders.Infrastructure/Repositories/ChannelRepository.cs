using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;

namespace Anaya.Orders.Infrastructure.Repositories;

/// <summary>Aggregate repository for Channels.</summary>
public sealed class ChannelRepository : EfRepository<Channel>, IChannelRepository
{
    public ChannelRepository(OrdersDbContext db)
        : base(db)
    {
    }
}
