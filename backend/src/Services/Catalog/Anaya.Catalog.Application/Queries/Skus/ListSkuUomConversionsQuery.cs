using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Skus;

/// <summary>Paged unit conversions for one SKU.</summary>
public sealed record ListSkuUomConversionsQuery(Guid SkuId, PaginationParams Paging)
    : IQuery<PagedResult<SkuUomConversionResponse>>;

public sealed class ListSkuUomConversionsQueryValidator : AbstractValidator<ListSkuUomConversionsQuery>
{
    public ListSkuUomConversionsQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListSkuUomConversionsQueryHandler
    : IRequestHandler<ListSkuUomConversionsQuery, Result<PagedResult<SkuUomConversionResponse>>>
{
    private readonly ISkuRepository _skus;
    private readonly ISkuUomConversionRepository _conversions;

    public ListSkuUomConversionsQueryHandler(ISkuRepository skus, ISkuUomConversionRepository conversions)
    {
        _skus = skus;
        _conversions = conversions;
    }

    public async Task<Result<PagedResult<SkuUomConversionResponse>>> Handle(
        ListSkuUomConversionsQuery query, CancellationToken ct)
    {
        if (!await _skus.ExistsAsync(s => s.Id == query.SkuId, ct))
        {
            return Result<PagedResult<SkuUomConversionResponse>>.Failure(
                Errors.NotFound($"SKU {query.SkuId} was not found."));
        }

        var page = await _conversions.ListAsync(c => c.SkuId == query.SkuId, query.Paging, ct);
        return Result<PagedResult<SkuUomConversionResponse>>.Success(
            new PagedResult<SkuUomConversionResponse>(
                page.Items.Select(SkuUomConversionResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
