using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Plans;

/// <summary>
/// Paged plan list, filterable by plan type, period, status and store.
/// </summary>
public sealed record ListPlansQuery(PaginationParams Paging, string? PlanType,
    string? Period, string? Status, Guid? StoreId)
    : IQuery<PagedResult<PlanResponse>>;

public sealed class ListPlansQueryValidator : AbstractValidator<ListPlansQuery>
{
    public ListPlansQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PlanType).Must(t => t is null
                or Domain.Plan.Sales or Domain.Plan.Otb or Domain.Plan.Assortment)
            .WithMessage("PlanType must be SALES, OTB or ASSORTMENT.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Plan.Draft or Domain.Plan.Approved)
            .WithMessage("Status must be DRAFT or APPROVED.");
    }
}

public sealed class ListPlansQueryHandler
    : IRequestHandler<ListPlansQuery, Result<PagedResult<PlanResponse>>>
{
    private readonly IPlanRepository _plans;

    public ListPlansQueryHandler(IPlanRepository plans)
    {
        _plans = plans;
    }

    public async Task<Result<PagedResult<PlanResponse>>> Handle(
        ListPlansQuery query, CancellationToken ct)
    {
        var page = await _plans.ListAsync(p =>
            (query.PlanType == null || p.PlanType == query.PlanType)
            && (query.Period == null || p.Period == query.Period)
            && (query.Status == null || p.Status == query.Status)
            && (query.StoreId == null || p.StoreId == query.StoreId),
            query.Paging, ct);
        return Result<PagedResult<PlanResponse>>.Success(
            new PagedResult<PlanResponse>(
                page.Items.Select(PlanResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
