using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.Reconciliations;

/// <summary>
/// Paged reconciliation list, filterable by type, period and status.
/// </summary>
public sealed record ListReconciliationsQuery(PaginationParams Paging, string? ReconType,
    string? Period, string? Status) : IQuery<PagedResult<ReconciliationResponse>>;

public sealed class ListReconciliationsQueryValidator
    : AbstractValidator<ListReconciliationsQuery>
{
    public ListReconciliationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ReconType).Must(t => t is null
                or Domain.Reconciliation.Bank or Domain.Reconciliation.Gst
                or Domain.Reconciliation.Stock)
            .WithMessage("ReconType must be BANK, GST or STOCK.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Reconciliation.Open or Domain.Reconciliation.Matched
                or Domain.Reconciliation.Difference)
            .WithMessage("Status must be OPEN, MATCHED or DIFFERENCE.");
    }
}

public sealed class ListReconciliationsQueryHandler
    : IRequestHandler<ListReconciliationsQuery, Result<PagedResult<ReconciliationResponse>>>
{
    private readonly IReconciliationRepository _reconciliations;

    public ListReconciliationsQueryHandler(IReconciliationRepository reconciliations)
    {
        _reconciliations = reconciliations;
    }

    public async Task<Result<PagedResult<ReconciliationResponse>>> Handle(
        ListReconciliationsQuery query, CancellationToken ct)
    {
        var page = await _reconciliations.ListAsync(r =>
            (query.ReconType == null || r.ReconType == query.ReconType)
            && (query.Period == null || r.Period == query.Period)
            && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ReconciliationResponse>>.Success(
            new PagedResult<ReconciliationResponse>(
                page.Items.Select(ReconciliationResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
