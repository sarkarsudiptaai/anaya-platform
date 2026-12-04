using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Settlements;

/// <summary>
/// Paged settlement list, filterable by status, method and reconciliation.
/// </summary>
public sealed record ListSettlementsQuery(PaginationParams Paging, string? Status,
    string? Method, bool? Reconciled) : IQuery<PagedResult<SettlementResponse>>;

public sealed class ListSettlementsQueryValidator : AbstractValidator<ListSettlementsQuery>
{
    public ListSettlementsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Settlement.Draft or Domain.Settlement.Completed
                or Domain.Settlement.Failed)
            .WithMessage("Status must be DRAFT, COMPLETED or FAILED.");
        RuleFor(x => x.Method).MaximumLength(64).When(x => x.Method is not null);
    }
}

public sealed class ListSettlementsQueryHandler
    : IRequestHandler<ListSettlementsQuery, Result<PagedResult<SettlementResponse>>>
{
    private readonly ISettlementRepository _settlements;

    public ListSettlementsQueryHandler(ISettlementRepository settlements)
    {
        _settlements = settlements;
    }

    public async Task<Result<PagedResult<SettlementResponse>>> Handle(
        ListSettlementsQuery query, CancellationToken ct)
    {
        var page = await _settlements.ListAsync(s =>
            (query.Status == null || s.Status == query.Status)
            && (query.Method == null || s.Method == query.Method)
            && (query.Reconciled == null || s.Reconciled == query.Reconciled),
            query.Paging, ct);
        return Result<PagedResult<SettlementResponse>>.Success(
            new PagedResult<SettlementResponse>(
                page.Items.Select(SettlementResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
