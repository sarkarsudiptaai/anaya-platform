using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Plans;
using Anaya.Planning.Application.Queries.Plans;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Sales, OTB and assortment plans per period. Reads need planning.read,
/// writes need planning.write. Lifecycle: DRAFT → APPROVED; an APPROVED plan
/// is never edited or deleted. Period naming and the store list come from
/// the master-data freeze — nothing is seeded here.
/// </summary>
[Route("api/plans")]
public sealed class PlansController : ApiControllerBase
{
    private readonly ISender _sender;

    public PlansController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<PlanResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? planType = null, [FromQuery] string? period = null,
        [FromQuery] string? status = null, [FromQuery] Guid? storeId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPlansQuery(new PaginationParams(page, pageSize), planType, period, status, storeId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PlanResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPlanByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<PlanResponse>> Create(
        [FromBody] CreatePlanRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePlanCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<PlanResponse>> Update(Guid id,
        [FromBody] UpdatePlanRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdatePlanCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<PlanResponse>> Approve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ApprovePlanCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeletePlanCommand(id), ct);
        return ToActionResult(result);
    }
}
