using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.Webhooks;

/// <summary>
/// Updates a webhook's event type and target URL, in either status. No
/// outbox event — a subscription edit is operational.
/// </summary>
public sealed record UpdateWebhookCommand(Guid WebhookId,
    UpdateWebhookRequest Request)
    : ICommand<WebhookResponse>;

public sealed class UpdateWebhookCommandValidator
    : AbstractValidator<UpdateWebhookCommand>
{
    public UpdateWebhookCommandValidator()
    {
        RuleFor(x => x.WebhookId).NotEmpty();
        RuleFor(x => x.Request.EventType).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.TargetUrl).NotEmpty().MaximumLength(1024)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("TargetUrl must be a valid absolute http(s) URL.");
    }
}

public sealed class UpdateWebhookCommandHandler
    : IRequestHandler<UpdateWebhookCommand, Result<WebhookResponse>>
{
    private readonly IWebhookRepository _webhooks;
    private readonly IUnitOfWork _uow;

    public UpdateWebhookCommandHandler(IWebhookRepository webhooks, IUnitOfWork uow)
    {
        _webhooks = webhooks;
        _uow = uow;
    }

    public async Task<Result<WebhookResponse>> Handle(
        UpdateWebhookCommand cmd, CancellationToken ct)
    {
        var webhook = await _webhooks.GetByIdAsync(cmd.WebhookId, ct);
        if (webhook is null)
        {
            return Result<WebhookResponse>.Failure(Errors.NotFound("Webhook"));
        }

        var updated = webhook.Update(cmd.Request.EventType, cmd.Request.TargetUrl);
        if (updated.IsFailure)
        {
            return Result<WebhookResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookResponse>.Success(WebhookResponse.From(webhook));
    }
}
