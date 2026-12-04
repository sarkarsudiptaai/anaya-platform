using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.WebhookDeliveries;

/// <summary>
/// Records one delivery attempt for a webhook, as PENDING. The outcome
/// is reported later via MarkDelivered / MarkFailed — this service does
/// not dispatch. A retry is a NEW delivery row, never a re-send of this
/// one. Emits <c>WebhookDeliveryRecorded</c>.
/// </summary>
public sealed record RecordWebhookDeliveryCommand(RecordWebhookDeliveryRequest Request)
    : ICommand<WebhookDeliveryResponse>;

public sealed class RecordWebhookDeliveryCommandValidator
    : AbstractValidator<RecordWebhookDeliveryCommand>
{
    public RecordWebhookDeliveryCommandValidator()
    {
        RuleFor(x => x.Request.WebhookId).NotEmpty();
    }
}

public sealed class RecordWebhookDeliveryCommandHandler
    : IRequestHandler<RecordWebhookDeliveryCommand, Result<WebhookDeliveryResponse>>
{
    private readonly IWebhookDeliveryRepository _deliveries;
    private readonly IWebhookRepository _webhooks;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RecordWebhookDeliveryCommandHandler(
        IWebhookDeliveryRepository deliveries, IWebhookRepository webhooks,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _deliveries = deliveries;
        _webhooks = webhooks;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WebhookDeliveryResponse>> Handle(
        RecordWebhookDeliveryCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _webhooks.GetByIdAsync(request.WebhookId, ct) is null)
        {
            return Result<WebhookDeliveryResponse>.Failure(
                Errors.NotFound("Webhook"));
        }

        var created = Domain.WebhookDelivery.Create(request.WebhookId, request.Payload);
        if (created.IsFailure)
        {
            return Result<WebhookDeliveryResponse>.Failure(created.Error!);
        }

        var delivery = created.Value!;
        _deliveries.Add(delivery);

        await _outbox.AddAsync("WebhookDelivery", delivery.Id,
            nameof(WebhookDeliveryRecorded),
            new WebhookDeliveryRecorded(_tenant.TenantId, delivery.Id,
                delivery.WebhookId, delivery.Status, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookDeliveryResponse>.Success(
            WebhookDeliveryResponse.From(delivery));
    }
}
