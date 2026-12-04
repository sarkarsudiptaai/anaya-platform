using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application.Commands.Channels;

/// <summary>
/// Creates a channel. Code is globally unique per the DDL — a duplicate
/// returns 409. Emits <c>ChannelCreated</c>: masters are meaningful
/// downstream (a new channel is a new way orders can arrive), unlike DRAFT
/// documents.
/// </summary>
public sealed record CreateChannelCommand(CreateChannelRequest Request)
    : ICommand<ChannelResponse>;

public sealed class CreateChannelCommandValidator : AbstractValidator<CreateChannelCommand>
{
    public CreateChannelCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateChannelCommandHandler
    : IRequestHandler<CreateChannelCommand, Result<ChannelResponse>>
{
    private readonly IChannelRepository _channels;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateChannelCommandHandler(IChannelRepository channels, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _channels = channels;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ChannelResponse>> Handle(CreateChannelCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _channels.ExistsAsync(c => c.Code == request.Code, ct))
        {
            return Result<ChannelResponse>.Failure(Errors.Conflict(
                $"Channel {request.Code} already exists."));
        }

        var created = Domain.Channel.Create(request.Code, request.Name);
        if (created.IsFailure)
        {
            return Result<ChannelResponse>.Failure(created.Error!);
        }

        var channel = created.Value!;
        _channels.Add(channel);

        await _outbox.AddAsync("Channel", channel.Id, nameof(ChannelCreated),
            new ChannelCreated(_tenant.TenantId, channel.Id, channel.Code, channel.Name,
                DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ChannelResponse>.Failure(Errors.Conflict(
                $"Channel {request.Code} already exists."));
        }

        return Result<ChannelResponse>.Success(ChannelResponse.From(channel));
    }
}
