using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.Dashlets;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// Dashlets (collection dashlets): one tile on a dashboard. A dashlet
/// shows either a set of KPIs or one report — never both, never neither.
/// Writes need reporting.write; the parent dashboard must exist (404)
/// and the caller must own it (403). The add and reorder routes are
/// nested under the dashboard, the way the UX addresses them; update and
/// remove address the dashlet itself.
/// </summary>
[Route("api/dashlets")]
public sealed class DashletsController : ApiControllerBase
{
    private readonly ISender _sender;

    public DashletsController(ISender sender)
    {
        _sender = sender;
    }

    /// <summary>The reorder body: the dashboard's dashlet ids, in their new order.</summary>
    public sealed record ReorderDashletsBody(IReadOnlyList<Guid> OrderedDashletIds);

    [HttpPost("/api/dashboards/{dashboardId:guid}/dashlets")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<DashletResponse>> Add(Guid dashboardId,
        [FromBody] AddDashletRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new AddDashletCommand(dashboardId, request, userId.Value!), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        // There is no get-by-id for a dashlet — a dashlet is always read
        // with its dashboard — so the Location points at the dashboard
        // read that contains it.
        return Created($"/api/dashboards/{dashboardId}/with-dashlets", result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<DashletResponse>> Update(Guid id,
        [FromBody] UpdateDashletRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new UpdateDashletCommand(id, request, userId.Value!), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult> Remove(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new RemoveDashletCommand(id, userId.Value!), ct);
        return ToActionResult(result);
    }

    [HttpPost("/api/dashboards/{dashboardId:guid}/dashlets/reorder")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<IReadOnlyList<DashletResponse>>> Reorder(Guid dashboardId,
        [FromBody] ReorderDashletsBody body, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(
            new ReorderDashletsCommand(dashboardId, body.OrderedDashletIds, userId.Value!), ct);
        return ToActionResult(result);
    }
}
