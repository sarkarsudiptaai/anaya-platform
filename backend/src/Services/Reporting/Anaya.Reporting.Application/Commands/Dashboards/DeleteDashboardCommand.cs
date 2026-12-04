using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashboards;

/// <summary>
/// Deletes a dashboard and its dashlets. Dashboards delete freely under
/// the ownership rule (see <see cref="Domain.Dashboard.MayManage"/>):
/// a USER dashboard only its creator, a ROLE dashboard any user holding
/// <c>reporting.write</c> — anyone else → 403. A missing dashboard → 404.
/// </summary>
public sealed record DeleteDashboardCommand(Guid DashboardId, Guid RequestedBy)
    : ICommand;

public sealed class DeleteDashboardCommandValidator : AbstractValidator<DeleteDashboardCommand>
{
    public DeleteDashboardCommandValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
        RuleFor(x => x.RequestedBy).NotEqual(Guid.Empty);
    }
}

public sealed class DeleteDashboardCommandHandler
    : IRequestHandler<DeleteDashboardCommand, Result>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;
    private readonly IUnitOfWork _uow;

    public DeleteDashboardCommandHandler(IDashboardRepository dashboards,
        IDashletRepository dashlets, IUnitOfWork uow)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteDashboardCommand cmd, CancellationToken ct)
    {
        var dashboard = await _dashboards.GetByIdAsync(cmd.DashboardId, ct);
        if (dashboard is null)
        {
            return Result.Failure(Errors.NotFound("Dashboard"));
        }

        if (!dashboard.MayManage(cmd.RequestedBy))
        {
            return Result.Failure(Errors.Forbidden(
                "Only the dashboard owner may delete it."));
        }

        var tiles = await _dashlets.ListByDashboardAsync(cmd.DashboardId, ct);
        foreach (var tile in tiles)
        {
            _dashlets.Remove(tile);
        }

        _dashboards.Remove(dashboard);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
