using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.Webhooks;

/// <summary>Reactivates an INACTIVE webhook. No outbox event — operational.</summary>
public sealed record ActivateWebhookCommand(Guid WebhookId)
    : ICommand<WebhookResponse>;

public sealed class ActivateWebhookCommandValidator
    : AbstractValidator<ActivateWebhookCommand>
{
    public ActivateWebhookCommandValidator()
    {
        RuleFor(x => x.WebhookId).NotEmpty();
    }
}

public sealed class ActivateWebhookCommandHandler
    : IRequestHandler<ActivateWebhookCommand, Result<WebhookResponse>>
{
    private readonly IWebhookRepository _webhooks;
    private readonly IUnitOfWork _uow;

    public ActivateWebhookCommandHandler(IWebhookRepository webhooks, IUnitOfWork uow)
    {
        _webhooks = webhooks;
        _uow = uow;
    }

    public async Task<Result<WebhookResponse>> Handle(
        ActivateWebhookCommand cmd, CancellationToken ct)
    {
        var webhook = await _webhooks.GetByIdAsync(cmd.WebhookId, ct);
        if (webhook is null)
        {
            return Result<WebhookResponse>.Failure(Errors.NotFound("Webhook"));
        }

        var activated = webhook.Activate();
        if (activated.IsFailure)
        {
            return Result<WebhookResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookResponse>.Success(WebhookResponse.From(webhook));
    }
}
