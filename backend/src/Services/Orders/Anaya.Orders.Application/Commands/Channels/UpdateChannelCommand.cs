using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Channels;

/// <summary>Renames a channel. The code is the channel's identity and never changes.</summary>
public sealed record UpdateChannelCommand(Guid ChannelId, UpdateChannelRequest Request)
    : ICommand<ChannelResponse>;

public sealed class UpdateChannelCommandValidator : AbstractValidator<UpdateChannelCommand>
{
    public UpdateChannelCommandValidator()
    {
        RuleFor(x => x.ChannelId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateChannelCommandHandler
    : IRequestHandler<UpdateChannelCommand, Result<ChannelResponse>>
{
    private readonly IChannelRepository _channels;
    private readonly IUnitOfWork _uow;

    public UpdateChannelCommandHandler(IChannelRepository channels, IUnitOfWork uow)
    {
        _channels = channels;
        _uow = uow;
    }

    public async Task<Result<ChannelResponse>> Handle(UpdateChannelCommand cmd,
        CancellationToken ct)
    {
        var channel = await _channels.GetByIdAsync(cmd.ChannelId, ct);
        if (channel is null)
        {
            return Result<ChannelResponse>.Failure(Errors.NotFound("Channel"));
        }

        var updated = channel.Update(cmd.Request.Name);
        if (updated.IsFailure)
        {
            return Result<ChannelResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ChannelResponse>.Success(ChannelResponse.From(channel));
    }
}
