using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Adjustments;

/// <summary>Paged adjustment list, filterable by SKU, store, or status.</summary>
public sealed record ListAdjustmentsQuery(PaginationParams Paging, Guid? SkuId, Guid? StoreId,
    string? Status) : IQuery<PagedResult<StockAdjustmentResponse>>;

public sealed class ListAdjustmentsQueryValidator : AbstractValidator<ListAdjustmentsQuery>
{
    public ListAdjustmentsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.StockAdjustment.Draft or Domain.StockAdjustment.PendingApproval
                or Domain.StockAdjustment.Approved or Domain.StockAdjustment.Posted
                or Domain.StockAdjustment.Rejected)
            .WithMessage("Status must be DRAFT, PENDING_APPROVAL, APPROVED, POSTED or REJECTED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListAdjustmentsQueryHandler : IRequestHandler<ListAdjustmentsQuery, Result<PagedResult<StockAdjustmentResponse>>>
{
    private readonly IStockAdjustmentRepository _adjustments;

    public ListAdjustmentsQueryHandler(IStockAdjustmentRepository adjustments)
    {
        _adjustments = adjustments;
    }

    public async Task<Result<PagedResult<StockAdjustmentResponse>>> Handle(ListAdjustmentsQuery query, CancellationToken ct)
    {
        var page = await _adjustments.ListAsync(a =>
            (!query.SkuId.HasValue || a.SkuId == query.SkuId.Value)
            && (!query.StoreId.HasValue || a.StoreId == query.StoreId.Value)
            && (query.Status == null || a.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<StockAdjustmentResponse>>.Success(new PagedResult<StockAdjustmentResponse>(
            page.Items.Select(StockAdjustmentResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
