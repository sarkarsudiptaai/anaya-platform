using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Allocations;

/// <summary>Paged allocation list, filterable by SKU, source/destination store, or status.</summary>
public sealed record ListAllocationsQuery(PaginationParams Paging, Guid? SkuId,
    Guid? FromStoreId, Guid? ToStoreId, string? Status)
    : IQuery<PagedResult<StockAllocationResponse>>;

public sealed class ListAllocationsQueryValidator : AbstractValidator<ListAllocationsQuery>
{
    public ListAllocationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.FromStoreId).NotEmpty().When(x => x.FromStoreId.HasValue);
        RuleFor(x => x.ToStoreId).NotEmpty().When(x => x.ToStoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.StockAllocation.Draft or Domain.StockAllocation.Approved
                or Domain.StockAllocation.Completed or Domain.StockAllocation.Cancelled)
            .WithMessage("Status must be DRAFT, APPROVED, COMPLETED or CANCELLED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListAllocationsQueryHandler : IRequestHandler<ListAllocationsQuery, Result<PagedResult<StockAllocationResponse>>>
{
    private readonly IStockAllocationRepository _allocations;

    public ListAllocationsQueryHandler(IStockAllocationRepository allocations)
    {
        _allocations = allocations;
    }

    public async Task<Result<PagedResult<StockAllocationResponse>>> Handle(ListAllocationsQuery query, CancellationToken ct)
    {
        var page = await _allocations.ListAsync(a =>
            (!query.SkuId.HasValue || a.SkuId == query.SkuId.Value)
            && (!query.FromStoreId.HasValue || a.FromStoreId == query.FromStoreId.Value)
            && (!query.ToStoreId.HasValue || a.ToStoreId == query.ToStoreId.Value)
            && (query.Status == null || a.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<StockAllocationResponse>>.Success(new PagedResult<StockAllocationResponse>(
            page.Items.Select(StockAllocationResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
