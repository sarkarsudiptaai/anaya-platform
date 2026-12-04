using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.ReportSnapshots;

/// <summary>One report snapshot by id. Unknown id → 404.</summary>
public sealed record GetReportSnapshotQuery(Guid SnapshotId)
    : IQuery<ReportSnapshotResponse>;

public sealed class GetReportSnapshotQueryValidator : AbstractValidator<GetReportSnapshotQuery>
{
    public GetReportSnapshotQueryValidator()
    {
        RuleFor(x => x.SnapshotId).NotEqual(Guid.Empty);
    }
}

public sealed class GetReportSnapshotQueryHandler
    : IRequestHandler<GetReportSnapshotQuery, Result<ReportSnapshotResponse>>
{
    private readonly IReportSnapshotRepository _snapshots;

    public GetReportSnapshotQueryHandler(IReportSnapshotRepository snapshots)
    {
        _snapshots = snapshots;
    }

    public async Task<Result<ReportSnapshotResponse>> Handle(GetReportSnapshotQuery query,
        CancellationToken ct)
    {
        var snapshot = await _snapshots.GetByIdAsync(query.SnapshotId, ct);
        if (snapshot is null)
        {
            return Result<ReportSnapshotResponse>.Failure(Errors.NotFound("Report snapshot"));
        }

        return Result<ReportSnapshotResponse>.Success(ReportSnapshotResponse.From(snapshot));
    }
}
