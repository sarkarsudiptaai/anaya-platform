using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.PurchaseOrders;

/// <summary>Paged purchase-order list (lines are not included — use GetById for lines).</summary>
public sealed record ListPurchaseOrdersQuery(PaginationParams Paging, Guid? SupplierId, Guid? StoreId,
    string? Status, string? Search) : IQuery<PagedResult<PurchaseOrderResponse>>;

public sealed class ListPurchaseOrdersQueryValidator : AbstractValidator<ListPurchaseOrdersQuery>
{
    public ListPurchaseOrdersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SupplierId).NotEmpty().When(x => x.SupplierId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.PurchaseOrder.Draft or Domain.PurchaseOrder.Sent
                or Domain.PurchaseOrder.PartiallyReceived or Domain.PurchaseOrder.Received
                or Domain.PurchaseOrder.Closed or Domain.PurchaseOrder.Cancelled)
            .WithMessage("Status must be DRAFT, SENT, PARTIALLY_RECEIVED, RECEIVED, CLOSED or CANCELLED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListPurchaseOrdersQueryHandler : IRequestHandler<ListPurchaseOrdersQuery, Result<PagedResult<PurchaseOrderResponse>>>
{
    private readonly IPurchaseOrderRepository _orders;

    public ListPurchaseOrdersQueryHandler(IPurchaseOrderRepository orders)
    {
        _orders = orders;
    }

    public async Task<Result<PagedResult<PurchaseOrderResponse>>> Handle(ListPurchaseOrdersQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _orders.ListAsync(o =>
            (!query.SupplierId.HasValue || o.SupplierId == query.SupplierId.Value)
            && (!query.StoreId.HasValue || o.StoreId == query.StoreId.Value)
            && (query.Status == null || o.Status == query.Status)
            && (search == null || o.PoNumber.ToLower().Contains(search)),
            query.Paging, ct);
        return Result<PagedResult<PurchaseOrderResponse>>.Success(new PagedResult<PurchaseOrderResponse>(
            page.Items.Select(o => PurchaseOrderResponse.From(o, Array.Empty<Domain.PurchaseOrderLine>())).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
