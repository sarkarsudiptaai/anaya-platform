using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashlets;

/// <summary>
/// Adds a dashlet to a dashboard. Emits <c>DashletAdded</c>. The creator
/// id travels in the command (from the JWT sub claim), never in the body.
/// The parent dashboard must exist (404) and the caller must own it
/// (403 — see <see cref="Dashboard.MayManage"/>).
/// </summary>
public sealed record AddDashletCommand(Guid DashboardId, AddDashletRequest Request,
    Guid CreatedBy)
    : ICommand<DashletResponse>;

public sealed class AddDashletCommandValidator : AbstractValidator<AddDashletCommand>
{
    public AddDashletCommandValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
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
        RuleFor(x => x.CreatedBy).NotEqual(Guid.Empty);
    }
}

public sealed class AddDashletCommandHandler
    : IRequestHandler<AddDashletCommand, Result<DashletResponse>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public AddDashletCommandHandler(IDashboardRepository dashboards, IDashletRepository dashlets,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<DashletResponse>> Handle(AddDashletCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var dashboard = await _dashboards.GetByIdAsync(cmd.DashboardId, ct);
        if (dashboard is null)
        {
            return Result<DashletResponse>.Failure(Errors.NotFound("Dashboard"));
        }

        if (!dashboard.MayManage(cmd.CreatedBy))
        {
            return Result<DashletResponse>.Failure(Errors.Forbidden(
                "Only the dashboard owner may add dashlets to it."));
        }

        var created = Dashlet.Create(_tenant.TenantId, cmd.DashboardId, request.Title,
            request.ChartType, request.KpiIds, request.ReportId, request.Dimensions,
            request.Filters, request.Position, cmd.CreatedBy);
        if (created.IsFailure)
        {
            return Result<DashletResponse>.Failure(created.Error!);
        }

        var dashlet = created.Value!;
        _dashlets.Add(dashlet);

        await _outbox.AddAsync("Dashlet", dashlet.Id, nameof(DashletAdded),
            new DashletAdded(_tenant.TenantId, dashlet.Id, dashlet.DashboardId,
                dashlet.Title, dashlet.ChartType, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<DashletResponse>.Success(DashletResponse.From(dashlet));
    }
}
