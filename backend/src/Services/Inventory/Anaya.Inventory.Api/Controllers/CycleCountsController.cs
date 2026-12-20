using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.CycleCounts;
using Anaya.Inventory.Application.Commands.Depth;
using Anaya.Inventory.Application.Commands.Handheld;
using Anaya.Inventory.Application.Queries.CycleCounts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Planned physical stock counts for a store on a date. Reads need
/// inventory.read, writes need inventory.write. Lifecycle: DRAFT →
/// IN_PROGRESS → COMPLETED → POSTED. Posting writes the counted variances
/// as signed corrections to the ledger; counts never edit past ledger rows.
/// </summary>
[Route("api/cycle-counts")]
public sealed class CycleCountsController : ApiControllerBase
{
    private readonly ISender _sender;

    public CycleCountsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<CycleCountResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCycleCountsQuery(new PaginationParams(page, pageSize), storeId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<CycleCountResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCycleCountByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<CycleCountLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCycleCountLinesQuery(id, new PaginationParams(page, pageSize), skuId), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountResponse>> Create(
        [FromBody] CreateCycleCountRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCycleCountCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountLineResponse>> AddLine(Guid id,
        [FromBody] AddCycleCountLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddCycleCountLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartCycleCountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteCycleCountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/post")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountResponse>> Post(Guid id, CancellationToken ct)
    {
        var poster = CurrentUserId();
        var result = await _sender.Send(
            new PostCycleCountCommand(id, poster.IsSuccess ? poster.Value : null), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/lines/{lineId:guid}/recount")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<CycleCountLineResponse>> Recount(Guid id, Guid lineId,
        [FromBody] RecountCycleCountLineRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(
            new RecountCycleCountLineCommand(id, lineId, request.CountedQty), ct));

    /// <summary>Recount queue (S-E6.4): variance beyond tolerance.</summary>
    [HttpGet("{id:guid}/recount-queue")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<RecountLineResponse>>> RecountQueue(
        Guid id, CancellationToken ct) =>
        ToActionResult(await _sender.Send(new ListRecountQueueQuery(id), ct));
}
