using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ByProducts;

/// <summary>Paged by-products, filterable by work order, SKU or disposal.</summary>
public sealed record ListByProductsQuery(PaginationParams Paging, Guid? WoId,
    Guid? SkuId, string? Disposal) : IQuery<PagedResult<ByProductResponse>>;

public sealed class ListByProductsQueryValidator : AbstractValidator<ListByProductsQuery>
{
    public ListByProductsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WoId).NotEmpty().When(x => x.WoId.HasValue);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.Disposal).Must(d => d is null
                or Domain.ByProduct.Restock or Domain.ByProduct.Scrap or Domain.ByProduct.Return)
            .WithMessage("Disposal must be RESTOCK, SCRAP or RETURN.")
            .When(x => x.Disposal is not null);
    }
}

public sealed class ListByProductsQueryHandler : IRequestHandler<ListByProductsQuery, Result<PagedResult<ByProductResponse>>>
{
    private readonly IByProductRepository _byProducts;

    public ListByProductsQueryHandler(IByProductRepository byProducts)
    {
        _byProducts = byProducts;
    }

    public async Task<Result<PagedResult<ByProductResponse>>> Handle(ListByProductsQuery query, CancellationToken ct)
    {
        var page = await _byProducts.ListAsync(b =>
            (!query.WoId.HasValue || b.WoId == query.WoId.Value)
            && (!query.SkuId.HasValue || b.SkuId == query.SkuId.Value)
            && (query.Disposal == null || b.Disposal == query.Disposal),
            query.Paging, ct);
        return Result<PagedResult<ByProductResponse>>.Success(new PagedResult<ByProductResponse>(
            page.Items.Select(ByProductResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
