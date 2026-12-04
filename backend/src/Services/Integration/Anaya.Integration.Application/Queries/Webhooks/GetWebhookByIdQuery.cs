using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.Webhooks;

public sealed record GetWebhookByIdQuery(Guid WebhookId)
    : IQuery<WebhookResponse>;

public sealed class GetWebhookByIdQueryValidator
    : AbstractValidator<GetWebhookByIdQuery>
{
    public GetWebhookByIdQueryValidator()
    {
        RuleFor(x => x.WebhookId).NotEmpty();
    }
}

public sealed class GetWebhookByIdQueryHandler
    : IRequestHandler<GetWebhookByIdQuery, Result<WebhookResponse>>
{
    private readonly IWebhookRepository _webhooks;

    public GetWebhookByIdQueryHandler(IWebhookRepository webhooks)
    {
        _webhooks = webhooks;
    }

    public async Task<Result<WebhookResponse>> Handle(
        GetWebhookByIdQuery query, CancellationToken ct)
    {
        var webhook = await _webhooks.GetByIdAsync(query.WebhookId, ct);
        if (webhook is null)
        {
            return Result<WebhookResponse>.Failure(Errors.NotFound("Webhook"));
        }

        return Result<WebhookResponse>.Success(WebhookResponse.From(webhook));
    }
}
