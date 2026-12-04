using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashlets;

/// <summary>
/// Replaces a dashlet's content (title, chart, source, dimensions,
/// filters, position). The caller must own the parent dashboard (403).
/// </summary>
public sealed record UpdateDashletCommand(Guid DashletId, UpdateDashletRequest Request,
    Guid RequestedBy)
    : ICommand<DashletResponse>;

public sealed class UpdateDashletCommandValidator : AbstractValidator<UpdateDashletCommand>
{
    public UpdateDashletCommandValidator()
    {
        RuleFor(x => x.DashletId).NotEqual(Guid.Empty);
        RuleFor(x => x.Request.Title).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.ChartType).Must(t => t is Dashlet.KpiCard or Dashlet.Line
                or Dashlet.Bar or Dashlet.Pie or Dashlet.Table or Dashlet.Gauge)
            .WithMessage("ChartType must be KPI_CARD, LINE, BAR, PIE, TABLE or GAUGE.");
        RuleFor(x => x.Request).Must(r =>
                (r.KpiIds.Count > 0) != !string.IsNullOrWhiteSpace(r.ReportId))
            .WithMessage("A dashlet shows either KPIs (kpiIds) or one report (reportId), never both and never neither.");
        RuleFor(x => x.Request.Position.X).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Position.Y).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Position.W).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Request.Position.H).GreaterThanOrEqualTo(1);
        RuleFor(x => x.RequestedBy).NotEqual(Guid.Empty);
    }
}

public sealed class UpdateDashletCommandHandler
    : IRequestHandler<UpdateDashletCommand, Result<DashletResponse>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;
    private readonly IUnitOfWork _uow;

    public UpdateDashletCommandHandler(IDashboardRepository dashboards,
        IDashletRepository dashlets, IUnitOfWork uow)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
        _uow = uow;
    }

    public async Task<Result<DashletResponse>> Handle(UpdateDashletCommand cmd,
        CancellationToken ct)
    {
        var dashlet = await _dashlets.GetByIdAsync(cmd.DashletId, ct);
        if (dashlet is null)
        {
            return Result<DashletResponse>.Failure(Errors.NotFound("Dashlet"));
        }

        var dashboard = await _dashboards.GetByIdAsync(dashlet.DashboardId, ct);
        if (dashboard is null || !dashboard.MayManage(cmd.RequestedBy))
        {
            return Result<DashletResponse>.Failure(Errors.Forbidden(
                "Only the dashboard owner may update its dashlets."));
        }

        var request = cmd.Request;
        var updated = dashlet.Update(request.Title, request.ChartType, request.KpiIds,
            request.ReportId, request.Dimensions, request.Filters, request.Position);
        if (updated.IsFailure)
        {
            return Result<DashletResponse>.Failure(updated.Error!);
        }

        _dashlets.Update(dashlet);
        await _uow.SaveChangesAsync(ct);
        return Result<DashletResponse>.Success(DashletResponse.From(dashlet));
    }
}
