using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.ReportSnapshots;

/// <summary>
/// Builds or refreshes a report snapshot from the current
/// <c>kpi_values</c> for one report, period and dimension cut. For each
/// KPI the report lists, the value is read from the value row at the
/// snapshot's own dimension level; a KPI with no such row reads null (a
/// snapshot never aggregates across dimension levels). The snapshot
/// becomes CURRENT; emits <c>ReportSnapshotComputed</c>. A recompute of a
/// report that does not exist → 404.
/// </summary>
public sealed record RecomputeReportCommand(RecomputeReportRequest Request)
    : ICommand<ReportSnapshotResponse>;

public sealed class RecomputeReportCommandValidator : AbstractValidator<RecomputeReportCommand>
{
    public RecomputeReportCommandValidator()
    {
        RuleFor(x => x.Request.ReportId).NotEmpty().MaximumLength(8);
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class RecomputeReportCommandHandler
    : IRequestHandler<RecomputeReportCommand, Result<ReportSnapshotResponse>>
{
    private readonly IReportDefinitionRepository _reports;
    private readonly IKpiValueRepository _values;
    private readonly IReportSnapshotRepository _snapshots;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RecomputeReportCommandHandler(IReportDefinitionRepository reports,
        IKpiValueRepository values, IReportSnapshotRepository snapshots,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reports = reports;
        _values = values;
        _snapshots = snapshots;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReportSnapshotResponse>> Handle(RecomputeReportCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var definition = await _reports.GetByReportIdAsync(request.ReportId, ct);
        if (definition is null)
        {
            return Result<ReportSnapshotResponse>.Failure(
                Errors.NotFound($"Report definition {request.ReportId}"));
        }

        var values = new Dictionary<string, decimal?>();
        foreach (var kpiId in definition.KpiIds)
        {
            var row = await _values.GetByKeyAsync(kpiId, request.Period,
                request.Dimensions, ct);
            values[kpiId] = row?.Value;
        }

        var computedAt = DateTimeOffset.UtcNow;
        var snapshot = await _snapshots.GetByKeyAsync(request.ReportId, request.Period,
            request.Dimensions, ct);
        if (snapshot is null)
        {
            var created = ReportSnapshot.Create(_tenant.TenantId, request.ReportId,
                request.Period, request.Dimensions, values, computedAt);
            if (created.IsFailure)
            {
                return Result<ReportSnapshotResponse>.Failure(created.Error!);
            }

            snapshot = created.Value!;
            _snapshots.Add(snapshot);
        }
        else
        {
            snapshot.Refresh(values, computedAt);
            _snapshots.Update(snapshot);
        }

        await _outbox.AddAsync("ReportSnapshot", snapshot.Id, nameof(ReportSnapshotComputed),
            new ReportSnapshotComputed(_tenant.TenantId, snapshot.Id, snapshot.ReportId,
                snapshot.Period, snapshot.Status, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReportSnapshotResponse>.Success(ReportSnapshotResponse.From(snapshot));
    }
}
