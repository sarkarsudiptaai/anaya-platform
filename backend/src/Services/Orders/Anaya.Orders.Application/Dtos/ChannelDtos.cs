using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateChannelRequest(string Code, string Name);

public sealed record UpdateChannelRequest(string Name);

public sealed record ChannelResponse(Guid Id, string Code, string Name,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ChannelResponse From(Channel e) => new(e.Id, e.Code, e.Name,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
