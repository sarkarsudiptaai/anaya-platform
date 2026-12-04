using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashlets;

/// <summary>
/// Reorders a dashboard's dashlets: the caller supplies the full ordered
/// list of dashlet ids (the set must match the dashboard's dashlets
/// exactly, else 400), and each dashlet is moved to a new row — Y is its
/// index in the list, X/W/H are kept. The caller must own the dashboard
/// (403). Returns the dashlets in their new order.
/// </summary>
public sealed record ReorderDashletsCommand(Guid DashboardId,
    IReadOnlyList<Guid> OrderedDashletIds, Guid RequestedBy)
    : ICommand<IReadOnlyList<DashletResponse>>;

public sealed class ReorderDashletsCommandValidator : AbstractValidator<ReorderDashletsCommand>
{
    public ReorderDashletsCommandValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
        RuleFor(x => x.OrderedDashletIds).NotEmpty()
            .WithMessage("OrderedDashletIds must list every dashlet of the dashboard, in order.");
        RuleFor(x => x.RequestedBy).NotEqual(Guid.Empty);
    }
}

public sealed class ReorderDashletsCommandHandler
    : IRequestHandler<ReorderDashletsCommand, Result<IReadOnlyList<DashletResponse>>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;
    private readonly IUnitOfWork _uow;

    public ReorderDashletsCommandHandler(IDashboardRepository dashboards,
        IDashletRepository dashlets, IUnitOfWork uow)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
        _uow = uow;
    }

    public async Task<Result<IReadOnlyList<DashletResponse>>> Handle(
        ReorderDashletsCommand cmd, CancellationToken ct)
    {
        var dashboard = await _dashboards.GetByIdAsync(cmd.DashboardId, ct);
        if (dashboard is null)
        {
            return Result<IReadOnlyList<DashletResponse>>.Failure(Errors.NotFound("Dashboard"));
        }

        if (!dashboard.MayManage(cmd.RequestedBy))
        {
            return Result<IReadOnlyList<DashletResponse>>.Failure(Errors.Forbidden(
                "Only the dashboard owner may reorder its dashlets."));
        }

        var existing = await _dashlets.ListByDashboardAsync(cmd.DashboardId, ct);
        var existingIds = existing.Select(d => d.Id).OrderBy(id => id).ToList();
        var requestedIds = cmd.OrderedDashletIds.OrderBy(id => id).ToList();
        if (!existingIds.SequenceEqual(requestedIds))
        {
            return Result<IReadOnlyList<DashletResponse>>.Failure(Errors.Validation(
                "OrderedDashletIds must list every dashlet of the dashboard exactly once."));
        }

        var byId = existing.ToDictionary(d => d.Id);
        var ordered = new List<DashletResponse>(cmd.OrderedDashletIds.Count);
        for (var i = 0; i < cmd.OrderedDashletIds.Count; i++)
        {
            var dashlet = byId[cmd.OrderedDashletIds[i]];
            var moved = dashlet.Move(new DashletPosition(
                dashlet.Position.X, i, dashlet.Position.W, dashlet.Position.H));
            if (moved.IsFailure)
            {
                return Result<IReadOnlyList<DashletResponse>>.Failure(moved.Error!);
            }

            _dashlets.Update(dashlet);
            ordered.Add(DashletResponse.From(dashlet));
        }

        await _uow.SaveChangesAsync(ct);
        return Result<IReadOnlyList<DashletResponse>>.Success(ordered);
    }
}
