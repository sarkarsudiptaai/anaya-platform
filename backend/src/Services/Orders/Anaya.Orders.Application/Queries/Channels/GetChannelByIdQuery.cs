using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Channels;

public sealed record GetChannelByIdQuery(Guid ChannelId) : IQuery<ChannelResponse>;

public sealed class GetChannelByIdQueryValidator : AbstractValidator<GetChannelByIdQuery>
{
    public GetChannelByIdQueryValidator()
    {
        RuleFor(x => x.ChannelId).NotEmpty();
    }
}

public sealed class GetChannelByIdQueryHandler
    : IRequestHandler<GetChannelByIdQuery, Result<ChannelResponse>>
{
    private readonly IChannelRepository _channels;

    public GetChannelByIdQueryHandler(IChannelRepository channels)
    {
        _channels = channels;
    }

    public async Task<Result<ChannelResponse>> Handle(GetChannelByIdQuery query,
        CancellationToken ct)
    {
        var channel = await _channels.GetByIdAsync(query.ChannelId, ct);
        if (channel is null)
        {
            return Result<ChannelResponse>.Failure(Errors.NotFound("Channel"));
        }

        return Result<ChannelResponse>.Success(ChannelResponse.From(channel));
    }
}
