using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.CycleCounts;

/// <summary>Paged cycle-count list, filterable by store or status.</summary>
public sealed record ListCycleCountsQuery(PaginationParams Paging, Guid? StoreId, string? Status)
    : IQuery<PagedResult<CycleCountResponse>>;

public sealed class ListCycleCountsQueryValidator : AbstractValidator<ListCycleCountsQuery>
{
    public ListCycleCountsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.CycleCount.Draft or Domain.CycleCount.InProgress
                or Domain.CycleCount.Completed or Domain.CycleCount.Posted)
            .WithMessage("Status must be DRAFT, IN_PROGRESS, COMPLETED or POSTED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListCycleCountsQueryHandler : IRequestHandler<ListCycleCountsQuery, Result<PagedResult<CycleCountResponse>>>
{
    private readonly ICycleCountRepository _counts;

    public ListCycleCountsQueryHandler(ICycleCountRepository counts)
    {
        _counts = counts;
    }

    public async Task<Result<PagedResult<CycleCountResponse>>> Handle(ListCycleCountsQuery query, CancellationToken ct)
    {
        var page = await _counts.ListAsync(c =>
            (!query.StoreId.HasValue || c.StoreId == query.StoreId.Value)
            && (query.Status == null || c.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<CycleCountResponse>>.Success(new PagedResult<CycleCountResponse>(
            page.Items.Select(CycleCountResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
