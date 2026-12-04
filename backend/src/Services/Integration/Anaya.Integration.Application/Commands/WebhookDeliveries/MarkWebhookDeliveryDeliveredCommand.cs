using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.WebhookDeliveries;

/// <summary>
/// Reports a successful dispatch: PENDING → DELIVERED, DeliveredAt
/// stamped, Attempts incremented. Terminal — a later attempt is a new
/// delivery row. Emits <c>WebhookDeliveryDelivered</c>.
/// </summary>
public sealed record MarkWebhookDeliveryDeliveredCommand(Guid WebhookDeliveryId)
    : ICommand<WebhookDeliveryResponse>;

public sealed class MarkWebhookDeliveryDeliveredCommandValidator
    : AbstractValidator<MarkWebhookDeliveryDeliveredCommand>
{
    public MarkWebhookDeliveryDeliveredCommandValidator()
    {
        RuleFor(x => x.WebhookDeliveryId).NotEmpty();
    }
}

public sealed class MarkWebhookDeliveryDeliveredCommandHandler
    : IRequestHandler<MarkWebhookDeliveryDeliveredCommand, Result<WebhookDeliveryResponse>>
{
    private readonly IWebhookDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkWebhookDeliveryDeliveredCommandHandler(
        IWebhookDeliveryRepository deliveries, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _deliveries = deliveries;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WebhookDeliveryResponse>> Handle(
        MarkWebhookDeliveryDeliveredCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.WebhookDeliveryId, ct);
        if (delivery is null)
        {
            return Result<WebhookDeliveryResponse>.Failure(
                Errors.NotFound("WebhookDelivery"));
        }

        var marked = delivery.MarkDelivered();
        if (marked.IsFailure)
        {
            return Result<WebhookDeliveryResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("WebhookDelivery", delivery.Id,
            nameof(WebhookDeliveryDelivered),
            new WebhookDeliveryDelivered(_tenant.TenantId, delivery.Id,
                delivery.WebhookId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookDeliveryResponse>.Success(
            WebhookDeliveryResponse.From(delivery));
    }
}
