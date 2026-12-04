using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Deliveries;

/// <summary>Paged delivery list, filterable by fulfilment, courier and status.</summary>
public sealed record ListDeliveriesQuery(PaginationParams Paging, Guid? FulfilmentId,
    string? Courier, string? Status) : IQuery<PagedResult<DeliveryResponse>>;

public sealed class ListDeliveriesQueryValidator : AbstractValidator<ListDeliveriesQuery>
{
    public ListDeliveriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FulfilmentId).NotEmpty().When(x => x.FulfilmentId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Delivery.Created
                or Domain.Delivery.InTransit or Domain.Delivery.Delivered
                or Domain.Delivery.Failed)
            .WithMessage("Status must be CREATED, IN_TRANSIT, DELIVERED or FAILED.");
    }
}

public sealed class ListDeliveriesQueryHandler
    : IRequestHandler<ListDeliveriesQuery, Result<PagedResult<DeliveryResponse>>>
{
    private readonly IDeliveryRepository _deliveries;

    public ListDeliveriesQueryHandler(IDeliveryRepository deliveries)
    {
        _deliveries = deliveries;
    }

    public async Task<Result<PagedResult<DeliveryResponse>>> Handle(
        ListDeliveriesQuery query, CancellationToken ct)
    {
        var page = await _deliveries.ListAsync(d =>
            (!query.FulfilmentId.HasValue || d.FulfilmentId == query.FulfilmentId.Value)
            && (query.Courier == null || d.Courier == query.Courier)
            && (query.Status == null || d.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<DeliveryResponse>>.Success(
            new PagedResult<DeliveryResponse>(
                page.Items.Select(DeliveryResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
