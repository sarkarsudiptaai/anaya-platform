using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.GoodsReceipts;

/// <summary>Paged goods-receipt list (lines are not included — use GetById for lines).</summary>
public sealed record ListGoodsReceiptsQuery(PaginationParams Paging, Guid? PurchaseOrderId, Guid? StoreId,
    string? Status, string? Search) : IQuery<PagedResult<GoodsReceiptResponse>>;

public sealed class ListGoodsReceiptsQueryValidator : AbstractValidator<ListGoodsReceiptsQuery>
{
    public ListGoodsReceiptsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PurchaseOrderId).NotEmpty().When(x => x.PurchaseOrderId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.GoodsReceipt.Draft or Domain.GoodsReceipt.QcPending
                or Domain.GoodsReceipt.Posted or Domain.GoodsReceipt.Rejected)
            .WithMessage("Status must be DRAFT, QC_PENDING, POSTED or REJECTED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListGoodsReceiptsQueryHandler : IRequestHandler<ListGoodsReceiptsQuery, Result<PagedResult<GoodsReceiptResponse>>>
{
    private readonly IGoodsReceiptRepository _receipts;

    public ListGoodsReceiptsQueryHandler(IGoodsReceiptRepository receipts)
    {
        _receipts = receipts;
    }

    public async Task<Result<PagedResult<GoodsReceiptResponse>>> Handle(ListGoodsReceiptsQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _receipts.ListAsync(g =>
            (!query.PurchaseOrderId.HasValue || g.PoId == query.PurchaseOrderId.Value)
            && (!query.StoreId.HasValue || g.StoreId == query.StoreId.Value)
            && (query.Status == null || g.Status == query.Status)
            && (search == null || g.GrnNumber.ToLower().Contains(search)),
            query.Paging, ct);
        return Result<PagedResult<GoodsReceiptResponse>>.Success(new PagedResult<GoodsReceiptResponse>(
            page.Items.Select(g => GoodsReceiptResponse.From(g, Array.Empty<Domain.GoodsReceiptLine>())).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
