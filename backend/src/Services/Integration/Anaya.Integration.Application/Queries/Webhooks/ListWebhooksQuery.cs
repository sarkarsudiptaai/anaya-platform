using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.Webhooks;

/// <summary>
/// Paged webhook list, filterable by owning system, event type and status.
/// </summary>
public sealed record ListWebhooksQuery(PaginationParams Paging,
    Guid? ExternalSystemId, string? EventType, string? Status)
    : IQuery<PagedResult<WebhookResponse>>;

public sealed class ListWebhooksQueryValidator
    : AbstractValidator<ListWebhooksQuery>
{
    public ListWebhooksQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ExternalSystemId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("ExternalSystemId must be empty or a valid id.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Webhook.Active or Domain.Webhook.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.");
    }
}

public sealed class ListWebhooksQueryHandler
    : IRequestHandler<ListWebhooksQuery, Result<PagedResult<WebhookResponse>>>
{
    private readonly IWebhookRepository _webhooks;

    public ListWebhooksQueryHandler(IWebhookRepository webhooks)
    {
        _webhooks = webhooks;
    }

    public async Task<Result<PagedResult<WebhookResponse>>> Handle(
        ListWebhooksQuery query, CancellationToken ct)
    {
        var page = await _webhooks.ListAsync(w =>
            (query.ExternalSystemId == null || w.ExternalSystemId == query.ExternalSystemId)
            && (query.EventType == null || w.EventType == query.EventType)
            && (query.Status == null || w.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<WebhookResponse>>.Success(
            new PagedResult<WebhookResponse>(
                page.Items.Select(WebhookResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
