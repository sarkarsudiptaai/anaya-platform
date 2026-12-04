using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.Webhooks;

/// <summary>
/// Deletes a webhook only while no delivery has ever been recorded
/// against it — deliveries are history (409 otherwise). Deactivation is
/// the normal retire path.
/// </summary>
public sealed record DeleteWebhookCommand(Guid WebhookId) : ICommand;

public sealed class DeleteWebhookCommandValidator
    : AbstractValidator<DeleteWebhookCommand>
{
    public DeleteWebhookCommandValidator()
    {
        RuleFor(x => x.WebhookId).NotEmpty();
    }
}

public sealed class DeleteWebhookCommandHandler
    : IRequestHandler<DeleteWebhookCommand, Result>
{
    private readonly IWebhookRepository _webhooks;
    private readonly IWebhookDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;

    public DeleteWebhookCommandHandler(IWebhookRepository webhooks,
        IWebhookDeliveryRepository deliveries, IUnitOfWork uow)
    {
        _webhooks = webhooks;
        _deliveries = deliveries;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteWebhookCommand cmd,
        CancellationToken ct)
    {
        var webhook = await _webhooks.GetByIdAsync(cmd.WebhookId, ct);
        if (webhook is null)
        {
            return Result.Failure(Errors.NotFound("Webhook"));
        }

        if (await _deliveries.ExistsAsync(
            d => d.WebhookId == cmd.WebhookId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "The webhook has deliveries and cannot be deleted."));
        }

        _webhooks.Remove(webhook);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
