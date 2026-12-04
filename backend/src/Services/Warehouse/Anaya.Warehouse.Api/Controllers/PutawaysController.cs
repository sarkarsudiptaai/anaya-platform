using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Putaways;
using Anaya.Warehouse.Application.Queries.Putaways;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Warehouse.Api.Controllers;

/// <summary>
/// Putaway work to move received goods from the dock into storage locations.
/// Reads need warehouse.read, writes need warehouse.write. Lifecycle: DRAFT →
/// IN_PROGRESS → COMPLETED. Completing a putaway emits
/// WarehousePutawayCompleted. Lines can only change while the putaway is DRAFT.
/// </summary>
[Route("api/putaways")]
public sealed class PutawaysController : ApiControllerBase
{
    private readonly ISender _sender;

    public PutawaysController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<PutawayResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? warehouseId = null, [FromQuery] string? status = null,
        [FromQuery] Guid? grnId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPutawaysQuery(new PaginationParams(page, pageSize), warehouseId, status, grnId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PutawayResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPutawayByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<PutawayLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPutawayLinesQuery(new PaginationParams(page, pageSize), id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PutawayResponse>> Create(
        [FromBody] CreatePutawayRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePutawayCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PutawayLineResponse>> AddLine(Guid id,
        [FromBody] AddPutawayLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddPutawayLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemovePutawayLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PutawayResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartPutawayCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<PutawayResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompletePutawayCommand(id), ct);
        return ToActionResult(result);
    }
}
