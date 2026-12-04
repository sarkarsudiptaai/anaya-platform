using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.Webhooks;

/// <summary>Deactivates an ACTIVE webhook. No outbox event — operational.</summary>
public sealed record DeactivateWebhookCommand(Guid WebhookId)
    : ICommand<WebhookResponse>;

public sealed class DeactivateWebhookCommandValidator
    : AbstractValidator<DeactivateWebhookCommand>
{
    public DeactivateWebhookCommandValidator()
    {
        RuleFor(x => x.WebhookId).NotEmpty();
    }
}

public sealed class DeactivateWebhookCommandHandler
    : IRequestHandler<DeactivateWebhookCommand, Result<WebhookResponse>>
{
    private readonly IWebhookRepository _webhooks;
    private readonly IUnitOfWork _uow;

    public DeactivateWebhookCommandHandler(IWebhookRepository webhooks, IUnitOfWork uow)
    {
        _webhooks = webhooks;
        _uow = uow;
    }

    public async Task<Result<WebhookResponse>> Handle(
        DeactivateWebhookCommand cmd, CancellationToken ct)
    {
        var webhook = await _webhooks.GetByIdAsync(cmd.WebhookId, ct);
        if (webhook is null)
        {
            return Result<WebhookResponse>.Failure(Errors.NotFound("Webhook"));
        }

        var deactivated = webhook.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<WebhookResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookResponse>.Success(WebhookResponse.From(webhook));
    }
}
