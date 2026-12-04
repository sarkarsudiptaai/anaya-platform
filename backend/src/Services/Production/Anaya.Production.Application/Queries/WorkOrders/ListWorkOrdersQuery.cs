using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.WorkOrders;

/// <summary>Paged work-order list, filterable by status, finished SKU, BOM, or WO number search.</summary>
public sealed record ListWorkOrdersQuery(PaginationParams Paging, Guid? FgSkuId, Guid? BomId,
    string? Status, string? Search) : IQuery<PagedResult<WorkOrderResponse>>;

public sealed class ListWorkOrdersQueryValidator : AbstractValidator<ListWorkOrdersQuery>
{
    public ListWorkOrdersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FgSkuId).NotEmpty().When(x => x.FgSkuId.HasValue);
        RuleFor(x => x.BomId).NotEmpty().When(x => x.BomId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.WorkOrder.Draft or Domain.WorkOrder.Released
                or Domain.WorkOrder.InProgress or Domain.WorkOrder.QcPending
                or Domain.WorkOrder.Completed or Domain.WorkOrder.Closed
                or Domain.WorkOrder.Cancelled)
            .WithMessage("Status must be DRAFT, RELEASED, IN_PROGRESS, QC_PENDING, COMPLETED, CLOSED or CANCELLED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListWorkOrdersQueryHandler : IRequestHandler<ListWorkOrdersQuery, Result<PagedResult<WorkOrderResponse>>>
{
    private readonly IWorkOrderRepository _workOrders;

    public ListWorkOrdersQueryHandler(IWorkOrderRepository workOrders)
    {
        _workOrders = workOrders;
    }

    public async Task<Result<PagedResult<WorkOrderResponse>>> Handle(ListWorkOrdersQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _workOrders.ListAsync(w =>
            (!query.FgSkuId.HasValue || w.FgSkuId == query.FgSkuId.Value)
            && (!query.BomId.HasValue || w.BomId == query.BomId.Value)
            && (query.Status == null || w.Status == query.Status)
            && (search == null || w.WoNumber.ToLower().Contains(search)),
            query.Paging, ct);
        return Result<PagedResult<WorkOrderResponse>>.Success(new PagedResult<WorkOrderResponse>(
            page.Items.Select(WorkOrderResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
