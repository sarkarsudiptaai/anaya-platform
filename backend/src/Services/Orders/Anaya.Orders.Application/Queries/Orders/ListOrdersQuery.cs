using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Orders;

/// <summary>
/// Paged order list, filterable by channel, B2B customer, retail customer,
/// store and status.
/// </summary>
public sealed record ListOrdersQuery(PaginationParams Paging, Guid? ChannelId,
    Guid? B2bCustomerId, Guid? CustomerId, Guid? StoreId, string? Status)
    : IQuery<PagedResult<OrderResponse>>;

public sealed class ListOrdersQueryValidator : AbstractValidator<ListOrdersQuery>
{
    public ListOrdersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ChannelId).NotEmpty().When(x => x.ChannelId.HasValue);
        RuleFor(x => x.B2bCustomerId).NotEmpty().When(x => x.B2bCustomerId.HasValue);
        RuleFor(x => x.CustomerId).NotEmpty().When(x => x.CustomerId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Order.Draft
                or Domain.Order.Confirmed or Domain.Order.Allocated
                or Domain.Order.Picked or Domain.Order.Packed
                or Domain.Order.Dispatched or Domain.Order.Delivered
                or Domain.Order.Closed or Domain.Order.Cancelled)
            .WithMessage("Status must be DRAFT, CONFIRMED, ALLOCATED, PICKED, PACKED, " +
                "DISPATCHED, DELIVERED, CLOSED or CANCELLED.");
    }
}

public sealed class ListOrdersQueryHandler
    : IRequestHandler<ListOrdersQuery, Result<PagedResult<OrderResponse>>>
{
    private readonly IOrderRepository _orders;

    public ListOrdersQueryHandler(IOrderRepository orders)
    {
        _orders = orders;
    }

    public async Task<Result<PagedResult<OrderResponse>>> Handle(ListOrdersQuery query,
        CancellationToken ct)
    {
        var page = await _orders.ListAsync(o =>
            (!query.ChannelId.HasValue || o.ChannelId == query.ChannelId.Value)
            && (!query.B2bCustomerId.HasValue || o.B2bCustomerId == query.B2bCustomerId.Value)
            && (!query.CustomerId.HasValue || o.CustomerId == query.CustomerId.Value)
            && (!query.StoreId.HasValue || o.StoreId == query.StoreId.Value)
            && (query.Status == null || o.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<OrderResponse>>.Success(new PagedResult<OrderResponse>(
            page.Items.Select(OrderResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
