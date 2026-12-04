using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.Dashboards;
using Anaya.Reporting.Application.Queries.Dashboards;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// Dashboard definitions (collection dashboards): a user's or a role's
/// dashboard. A USER dashboard is managed only by its creator; a ROLE
/// dashboard by any user holding reporting.write (the permission is
/// enforced at the Api layer; ownership is enforced in the handlers).
/// Reads need reporting.read, writes need reporting.write. The
/// with-dashlets read is the dashlet UX's single fetch — one call returns
/// the dashboard and its dashlets in position order.
/// </summary>
[Route("api/dashboards")]
public sealed class DashboardsController : ApiControllerBase
{
    private readonly ISender _sender;

    public DashboardsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<DashboardResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? ownerType = null, [FromQuery] string? ownerId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListDashboardsQuery(new PaginationParams(page, pageSize), ownerType, ownerId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<DashboardResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetDashboardByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/with-dashlets")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<DashboardWithDashletsResponse>> GetWithDashlets(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetDashboardWithDashletsQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<DashboardResponse>> Create(
        [FromBody] CreateDashboardRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new CreateDashboardCommand(request, userId.Value!), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<DashboardResponse>> Update(Guid id,
        [FromBody] UpdateDashboardRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new UpdateDashboardCommand(id, request, userId.Value!), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new DeleteDashboardCommand(id, userId.Value!), ct);
        return ToActionResult(result);
    }
}
