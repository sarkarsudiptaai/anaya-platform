using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Channels;

/// <summary>Paged channel list.</summary>
public sealed record ListChannelsQuery(PaginationParams Paging) : IQuery<PagedResult<ChannelResponse>>;

public sealed class ListChannelsQueryValidator : AbstractValidator<ListChannelsQuery>
{
    public ListChannelsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListChannelsQueryHandler
    : IRequestHandler<ListChannelsQuery, Result<PagedResult<ChannelResponse>>>
{
    private readonly IChannelRepository _channels;

    public ListChannelsQueryHandler(IChannelRepository channels)
    {
        _channels = channels;
    }

    public async Task<Result<PagedResult<ChannelResponse>>> Handle(ListChannelsQuery query,
        CancellationToken ct)
    {
        var page = await _channels.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<ChannelResponse>>.Success(new PagedResult<ChannelResponse>(
            page.Items.Select(ChannelResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
