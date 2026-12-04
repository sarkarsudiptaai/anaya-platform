using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashboards;

/// <summary>
/// Updates a dashboard's name and default flag. Only the owner may
/// update: a USER dashboard only its creator, a ROLE dashboard any user
/// holding <c>reporting.write</c> (enforced at the Api layer) — anyone
/// else → 403.
/// </summary>
public sealed record UpdateDashboardCommand(Guid DashboardId, UpdateDashboardRequest Request,
    Guid RequestedBy)
    : ICommand<DashboardResponse>;

public sealed class UpdateDashboardCommandValidator : AbstractValidator<UpdateDashboardCommand>
{
    public UpdateDashboardCommandValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.RequestedBy).NotEqual(Guid.Empty);
    }
}

public sealed class UpdateDashboardCommandHandler
    : IRequestHandler<UpdateDashboardCommand, Result<DashboardResponse>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IUnitOfWork _uow;

    public UpdateDashboardCommandHandler(IDashboardRepository dashboards, IUnitOfWork uow)
    {
        _dashboards = dashboards;
        _uow = uow;
    }

    public async Task<Result<DashboardResponse>> Handle(UpdateDashboardCommand cmd,
        CancellationToken ct)
    {
        var dashboard = await _dashboards.GetByIdAsync(cmd.DashboardId, ct);
        if (dashboard is null)
        {
            return Result<DashboardResponse>.Failure(Errors.NotFound("Dashboard"));
        }

        if (!dashboard.MayManage(cmd.RequestedBy))
        {
            return Result<DashboardResponse>.Failure(Errors.Forbidden(
                "Only the dashboard owner may update it."));
        }

        var updated = dashboard.Update(cmd.Request.Name, cmd.Request.IsDefault);
        if (updated.IsFailure)
        {
            return Result<DashboardResponse>.Failure(updated.Error!);
        }

        _dashboards.Update(dashboard);
        await _uow.SaveChangesAsync(ct);
        return Result<DashboardResponse>.Success(DashboardResponse.From(dashboard));
    }
}
