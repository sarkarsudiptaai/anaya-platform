using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.Webhooks;

/// <summary>
/// Registers an outbound webhook subscription for an external system.
/// This service only REGISTERS the subscription — the actual HTTP dispatch
/// is a swappable interface (<c>IWebhookDispatcher</c>, log-only default,
/// placeholder) and no live call is made here. Emits
/// <c>WebhookRegistered</c>.
/// </summary>
public sealed record CreateWebhookCommand(CreateWebhookRequest Request)
    : ICommand<WebhookResponse>;

public sealed class CreateWebhookCommandValidator
    : AbstractValidator<CreateWebhookCommand>
{
    public CreateWebhookCommandValidator()
    {
        RuleFor(x => x.Request.ExternalSystemId).NotEmpty();
        RuleFor(x => x.Request.EventType).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.TargetUrl).NotEmpty().MaximumLength(1024)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("TargetUrl must be a valid absolute http(s) URL.");
    }
}

public sealed class CreateWebhookCommandHandler
    : IRequestHandler<CreateWebhookCommand, Result<WebhookResponse>>
{
    private readonly IWebhookRepository _webhooks;
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateWebhookCommandHandler(IWebhookRepository webhooks,
        IExternalSystemRepository systems, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _webhooks = webhooks;
        _systems = systems;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WebhookResponse>> Handle(
        CreateWebhookCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _systems.GetByIdAsync(request.ExternalSystemId, ct) is null)
        {
            return Result<WebhookResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        var created = Domain.Webhook.Create(request.ExternalSystemId,
            request.EventType, request.TargetUrl);
        if (created.IsFailure)
        {
            return Result<WebhookResponse>.Failure(created.Error!);
        }

        var webhook = created.Value!;
        _webhooks.Add(webhook);

        await _outbox.AddAsync("Webhook", webhook.Id,
            nameof(WebhookRegistered),
            new WebhookRegistered(_tenant.TenantId, webhook.Id,
                webhook.ExternalSystemId, webhook.EventType,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookResponse>.Success(WebhookResponse.From(webhook));
    }
}
