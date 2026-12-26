using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.WebhookDeliveries;

/// <summary>
/// Paged delivery list, filterable by webhook and status.
/// </summary>
public sealed record ListWebhookDeliveriesQuery(PaginationParams Paging,
    Guid? WebhookId, string? Status)
    : IQuery<PagedResult<WebhookDeliveryResponse>>;

public sealed class ListWebhookDeliveriesQueryValidator
    : AbstractValidator<ListWebhookDeliveriesQuery>
{
    public ListWebhookDeliveriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WebhookId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("WebhookId must be empty or a valid id.");
        // Slice A: RETRYING/DEAD_LETTER are real dispatcher statuses
        // (Slice 14) — the filter must accept them.
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.WebhookDelivery.Pending or Domain.WebhookDelivery.Delivered
                or Domain.WebhookDelivery.Failed or Domain.WebhookDelivery.Retrying
                or Domain.WebhookDelivery.DeadLetter)
            .WithMessage("Status must be PENDING, DELIVERED, FAILED, RETRYING or DEAD_LETTER.");
    }
}

public sealed class ListWebhookDeliveriesQueryHandler
    : IRequestHandler<ListWebhookDeliveriesQuery,
        Result<PagedResult<WebhookDeliveryResponse>>>
{
    private readonly IWebhookDeliveryRepository _deliveries;

    public ListWebhookDeliveriesQueryHandler(IWebhookDeliveryRepository deliveries)
    {
        _deliveries = deliveries;
    }

    public async Task<Result<PagedResult<WebhookDeliveryResponse>>> Handle(
        ListWebhookDeliveriesQuery query, CancellationToken ct)
    {
        var page = await _deliveries.ListAsync(d =>
            (query.WebhookId == null || d.WebhookId == query.WebhookId)
            && (query.Status == null || d.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<WebhookDeliveryResponse>>.Success(
            new PagedResult<WebhookDeliveryResponse>(
                page.Items.Select(WebhookDeliveryResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
