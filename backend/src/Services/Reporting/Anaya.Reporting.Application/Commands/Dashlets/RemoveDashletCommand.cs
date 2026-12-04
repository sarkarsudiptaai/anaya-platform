using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashlets;

/// <summary>
/// Removes one dashlet. Dashlets delete freely under the parent
/// dashboard's ownership rule (403 otherwise). A missing dashlet → 404.
/// </summary>
public sealed record RemoveDashletCommand(Guid DashletId, Guid RequestedBy)
    : ICommand;

public sealed class RemoveDashletCommandValidator : AbstractValidator<RemoveDashletCommand>
{
    public RemoveDashletCommandValidator()
    {
        RuleFor(x => x.DashletId).NotEqual(Guid.Empty);
        RuleFor(x => x.RequestedBy).NotEqual(Guid.Empty);
    }
}

public sealed class RemoveDashletCommandHandler
    : IRequestHandler<RemoveDashletCommand, Result>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;
    private readonly IUnitOfWork _uow;

    public RemoveDashletCommandHandler(IDashboardRepository dashboards,
        IDashletRepository dashlets, IUnitOfWork uow)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveDashletCommand cmd, CancellationToken ct)
    {
        var dashlet = await _dashlets.GetByIdAsync(cmd.DashletId, ct);
        if (dashlet is null)
        {
            return Result.Failure(Errors.NotFound("Dashlet"));
        }

        var dashboard = await _dashboards.GetByIdAsync(dashlet.DashboardId, ct);
        if (dashboard is null || !dashboard.MayManage(cmd.RequestedBy))
        {
            return Result.Failure(Errors.Forbidden(
                "Only the dashboard owner may remove its dashlets."));
        }

        _dashlets.Remove(dashlet);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
