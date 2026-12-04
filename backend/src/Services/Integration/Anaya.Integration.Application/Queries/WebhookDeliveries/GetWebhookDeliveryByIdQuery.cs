using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.WebhookDeliveries;

public sealed record GetWebhookDeliveryByIdQuery(Guid WebhookDeliveryId)
    : IQuery<WebhookDeliveryResponse>;

public sealed class GetWebhookDeliveryByIdQueryValidator
    : AbstractValidator<GetWebhookDeliveryByIdQuery>
{
    public GetWebhookDeliveryByIdQueryValidator()
    {
        RuleFor(x => x.WebhookDeliveryId).NotEmpty();
    }
}

public sealed class GetWebhookDeliveryByIdQueryHandler
    : IRequestHandler<GetWebhookDeliveryByIdQuery, Result<WebhookDeliveryResponse>>
{
    private readonly IWebhookDeliveryRepository _deliveries;

    public GetWebhookDeliveryByIdQueryHandler(IWebhookDeliveryRepository deliveries)
    {
        _deliveries = deliveries;
    }

    public async Task<Result<WebhookDeliveryResponse>> Handle(
        GetWebhookDeliveryByIdQuery query, CancellationToken ct)
    {
        var delivery = await _deliveries.GetByIdAsync(query.WebhookDeliveryId, ct);
        if (delivery is null)
        {
            return Result<WebhookDeliveryResponse>.Failure(
                Errors.NotFound("WebhookDelivery"));
        }

        return Result<WebhookDeliveryResponse>.Success(
            WebhookDeliveryResponse.From(delivery));
    }
}
