using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using MediatR;
using FluentValidation;

namespace Anaya.Orders.Application.Commands.Channels;

/// <summary>
/// Deletes a channel. Guarded: a channel with orders still referencing it
/// cannot be deleted (409). There is no deactivate state on channels — a
/// channel that must stop taking orders is deleted only once it has none.
/// </summary>
public sealed record DeleteChannelCommand(Guid ChannelId) : ICommand;

public sealed class DeleteChannelCommandValidator : AbstractValidator<DeleteChannelCommand>
{
    public DeleteChannelCommandValidator()
    {
        RuleFor(x => x.ChannelId).NotEmpty();
    }
}

public sealed class DeleteChannelCommandHandler
    : IRequestHandler<DeleteChannelCommand, Result>
{
    private readonly IChannelRepository _channels;
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public DeleteChannelCommandHandler(IChannelRepository channels, IOrderRepository orders,
        IUnitOfWork uow)
    {
        _channels = channels;
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteChannelCommand cmd, CancellationToken ct)
    {
        var channel = await _channels.GetByIdAsync(cmd.ChannelId, ct);
        if (channel is null)
        {
            return Result.Failure(Errors.NotFound("Channel"));
        }

        if (await _orders.ExistsAsync(o => o.ChannelId == cmd.ChannelId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Channel cannot be deleted: orders still reference it."));
        }

        _channels.Remove(channel);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
