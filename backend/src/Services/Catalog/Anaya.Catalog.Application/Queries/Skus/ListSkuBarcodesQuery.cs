using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Skus;

/// <summary>All barcodes registered to one SKU (S-E6.2), active first.</summary>
public sealed record ListSkuBarcodesQuery(Guid SkuId, PaginationParams Pagination)
    : IQuery<PagedResult<SkuBarcodeResponse>>;

public sealed class ListSkuBarcodesQueryValidator
    : AbstractValidator<ListSkuBarcodesQuery>
{
    public ListSkuBarcodesQueryValidator() => RuleFor(x => x.SkuId).NotEmpty();
}

public sealed class ListSkuBarcodesQueryHandler
    : IRequestHandler<ListSkuBarcodesQuery, Result<PagedResult<SkuBarcodeResponse>>>
{
    private readonly ISkuBarcodeRepository _barcodes;
    public ListSkuBarcodesQueryHandler(ISkuBarcodeRepository barcodes) =>
        _barcodes = barcodes;

    public async Task<Result<PagedResult<SkuBarcodeResponse>>> Handle(
        ListSkuBarcodesQuery query, CancellationToken ct)
    {
        var page = await _barcodes.ListAsync(b => b.SkuId == query.SkuId,
            query.Pagination, ct);
        return Result<PagedResult<SkuBarcodeResponse>>.Success(
            new PagedResult<SkuBarcodeResponse>(
                page.Items.Select(SkuBarcodeResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
