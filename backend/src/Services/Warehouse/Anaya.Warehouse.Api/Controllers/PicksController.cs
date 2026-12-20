using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Queries.Picks;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Warehouse.Api.Controllers;

/// <summary>
/// Picking work to collect ordered goods from storage locations for dispatch.
/// Reads need warehouse.read, writes need warehouse.write. Lifecycle: DRAFT →
/// IN_PROGRESS → COMPLETED, CANCELLED from DRAFT / IN_PROGRESS. Completing a
/// pick emits WarehousePickCompleted. Lines can only change while the pick is
/// DRAFT.
/// </summary>
[Route("api/picks")]
public sealed class PicksController : ApiControllerBase
{
    private readonly ISender _sender;

    public PicksController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<PickResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? warehouseId = null, [FromQuery] string? status = null,
        [FromQuery] Guid? orderId = null, [FromQuery] Guid? picker = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPicksQuery(new PaginationParams(page, pageSize), warehouseId, status, orderId, picker), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PickResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPickByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<PickLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPickLinesQuery(new PaginationParams(page, pageSize), id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PickResponse>> Create(
        [FromBody] CreatePickRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePickCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PickLineResponse>> AddLine(Guid id,
        [FromBody] AddPickLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddPickLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemovePickLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PickResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartPickCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PickResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompletePickCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PickResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelPickCommand(id), ct);
        return ToActionResult(result);
    }

    /// <summary>Scan-to-pick verification (S-E6.5): location → product,
    /// wrong scan blocked, continuous scans accumulate, carton recorded.</summary>
    [HttpPost("{id:guid}/scan")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<ScanPickResponse>> Scan(Guid id,
        [FromBody] ScanPickRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(new ScanPickCommand(id, request), ct));
}
