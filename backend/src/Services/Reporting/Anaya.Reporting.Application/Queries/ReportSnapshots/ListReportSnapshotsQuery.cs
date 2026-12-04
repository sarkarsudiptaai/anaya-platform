using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.ReportSnapshots;

/// <summary>
/// Paged report snapshot list, filterable by report, period and status
/// (CURRENT / STALE).
/// </summary>
public sealed record ListReportSnapshotsQuery(PaginationParams Paging, string? ReportId,
    string? Period, string? Status)
    : IQuery<PagedResult<ReportSnapshotResponse>>;

public sealed class ListReportSnapshotsQueryValidator : AbstractValidator<ListReportSnapshotsQuery>
{
    public ListReportSnapshotsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ReportSnapshot.Current or Domain.ReportSnapshot.Stale)
            .WithMessage("Status must be CURRENT or STALE.");
    }
}

public sealed class ListReportSnapshotsQueryHandler
    : IRequestHandler<ListReportSnapshotsQuery, Result<PagedResult<ReportSnapshotResponse>>>
{
    private readonly IReportSnapshotRepository _snapshots;

    public ListReportSnapshotsQueryHandler(IReportSnapshotRepository snapshots)
    {
        _snapshots = snapshots;
    }

    public async Task<Result<PagedResult<ReportSnapshotResponse>>> Handle(
        ListReportSnapshotsQuery query, CancellationToken ct)
    {
        var page = await _snapshots.ListAsync(
            s => (query.ReportId == null || s.ReportId == query.ReportId)
                && (query.Period == null || s.Period == query.Period)
                && (query.Status == null || s.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ReportSnapshotResponse>>.Success(
            new PagedResult<ReportSnapshotResponse>(
                page.Items.Select(ReportSnapshotResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
