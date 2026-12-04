using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Variants;

/// <summary>Paged variants inside one variant group.</summary>
public sealed record ListSkuVariantsQuery(Guid VariantGroupId, PaginationParams Paging)
    : IQuery<PagedResult<SkuVariantResponse>>;

public sealed class ListSkuVariantsQueryValidator : AbstractValidator<ListSkuVariantsQuery>
{
    public ListSkuVariantsQueryValidator()
    {
        RuleFor(x => x.VariantGroupId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListSkuVariantsQueryHandler
    : IRequestHandler<ListSkuVariantsQuery, Result<PagedResult<SkuVariantResponse>>>
{
    private readonly IVariantGroupRepository _groups;
    private readonly ISkuVariantRepository _variants;

    public ListSkuVariantsQueryHandler(IVariantGroupRepository groups, ISkuVariantRepository variants)
    {
        _groups = groups;
        _variants = variants;
    }

    public async Task<Result<PagedResult<SkuVariantResponse>>> Handle(ListSkuVariantsQuery query, CancellationToken ct)
    {
        if (!await _groups.ExistsAsync(g => g.Id == query.VariantGroupId, ct))
        {
            return Result<PagedResult<SkuVariantResponse>>.Failure(
                Errors.NotFound($"Variant group {query.VariantGroupId} was not found."));
        }

        var page = await _variants.ListAsync(v => v.VariantGroupId == query.VariantGroupId, query.Paging, ct);
        return Result<PagedResult<SkuVariantResponse>>.Success(new PagedResult<SkuVariantResponse>(
            page.Items.Select(SkuVariantResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
