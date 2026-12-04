using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Assortments;

/// <summary>
/// Paged assortment list, filterable by store, SKU and status.
/// </summary>
public sealed record ListAssortmentsQuery(PaginationParams Paging, Guid? StoreId,
    Guid? SkuId, string? Status)
    : IQuery<PagedResult<AssortmentResponse>>;

public sealed class ListAssortmentsQueryValidator : AbstractValidator<ListAssortmentsQuery>
{
    public ListAssortmentsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Assortment.Listed or Domain.Assortment.Delisted)
            .WithMessage("Status must be LISTED or DELISTED.");
    }
}

public sealed class ListAssortmentsQueryHandler
    : IRequestHandler<ListAssortmentsQuery, Result<PagedResult<AssortmentResponse>>>
{
    private readonly IAssortmentRepository _assortments;

    public ListAssortmentsQueryHandler(IAssortmentRepository assortments)
    {
        _assortments = assortments;
    }

    public async Task<Result<PagedResult<AssortmentResponse>>> Handle(
        ListAssortmentsQuery query, CancellationToken ct)
    {
        var page = await _assortments.ListAsync(a =>
            (query.StoreId == null || a.StoreId == query.StoreId)
            && (query.SkuId == null || a.SkuId == query.SkuId)
            && (query.Status == null || a.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<AssortmentResponse>>.Success(
            new PagedResult<AssortmentResponse>(
                page.Items.Select(AssortmentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
