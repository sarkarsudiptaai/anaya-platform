using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.WebhookDeliveries;

/// <summary>
/// Reports a failed dispatch: PENDING → FAILED, LastError recorded,
/// Attempts incremented. Terminal — a retry is a NEW delivery row, never
/// a re-send of this one. Emits <c>WebhookDeliveryFailed</c>.
/// </summary>
public sealed record MarkWebhookDeliveryFailedCommand(Guid WebhookDeliveryId,
    MarkWebhookDeliveryFailedRequest Request)
    : ICommand<WebhookDeliveryResponse>;

public sealed class MarkWebhookDeliveryFailedCommandValidator
    : AbstractValidator<MarkWebhookDeliveryFailedCommand>
{
    public MarkWebhookDeliveryFailedCommandValidator()
    {
        RuleFor(x => x.WebhookDeliveryId).NotEmpty();
        RuleFor(x => x.Request.LastError).MaximumLength(2000);
    }
}

public sealed class MarkWebhookDeliveryFailedCommandHandler
    : IRequestHandler<MarkWebhookDeliveryFailedCommand, Result<WebhookDeliveryResponse>>
{
    private readonly IWebhookDeliveryRepository _deliveries;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkWebhookDeliveryFailedCommandHandler(
        IWebhookDeliveryRepository deliveries, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _deliveries = deliveries;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WebhookDeliveryResponse>> Handle(
        MarkWebhookDeliveryFailedCommand cmd, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(cmd.WebhookDeliveryId, ct);
        if (delivery is null)
        {
            return Result<WebhookDeliveryResponse>.Failure(
                Errors.NotFound("WebhookDelivery"));
        }

        var marked = delivery.MarkFailed(cmd.Request.LastError);
        if (marked.IsFailure)
        {
            return Result<WebhookDeliveryResponse>.Failure(marked.Error!);
        }

        await _outbox.AddAsync("WebhookDelivery", delivery.Id,
            nameof(WebhookDeliveryFailed),
            new WebhookDeliveryFailed(_tenant.TenantId, delivery.Id,
                delivery.WebhookId, delivery.LastError, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<WebhookDeliveryResponse>.Success(
            WebhookDeliveryResponse.From(delivery));
    }
}
