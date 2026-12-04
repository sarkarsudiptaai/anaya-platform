using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ProductionReceipts;

/// <summary>Paged production receipts, filterable by work order or finished SKU.</summary>
public sealed record ListProductionReceiptsQuery(PaginationParams Paging, Guid? WoId,
    Guid? FgSkuId) : IQuery<PagedResult<ProductionReceiptResponse>>;

public sealed class ListProductionReceiptsQueryValidator : AbstractValidator<ListProductionReceiptsQuery>
{
    public ListProductionReceiptsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WoId).NotEmpty().When(x => x.WoId.HasValue);
        RuleFor(x => x.FgSkuId).NotEmpty().When(x => x.FgSkuId.HasValue);
    }
}

public sealed class ListProductionReceiptsQueryHandler : IRequestHandler<ListProductionReceiptsQuery, Result<PagedResult<ProductionReceiptResponse>>>
{
    private readonly IProductionReceiptRepository _receipts;

    public ListProductionReceiptsQueryHandler(IProductionReceiptRepository receipts)
    {
        _receipts = receipts;
    }

    public async Task<Result<PagedResult<ProductionReceiptResponse>>> Handle(ListProductionReceiptsQuery query, CancellationToken ct)
    {
        var page = await _receipts.ListAsync(r =>
            (!query.WoId.HasValue || r.WoId == query.WoId.Value)
            && (!query.FgSkuId.HasValue || r.FgSkuId == query.FgSkuId.Value),
            query.Paging, ct);
        return Result<PagedResult<ProductionReceiptResponse>>.Success(new PagedResult<ProductionReceiptResponse>(
            page.Items.Select(ProductionReceiptResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
