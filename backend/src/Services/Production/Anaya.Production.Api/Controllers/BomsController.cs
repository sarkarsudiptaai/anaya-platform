using Anaya.Production.Application;
using Anaya.Production.Application.Commands.Boms;
using Anaya.Production.Application.Queries.Boms;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Bills of materials. Reads need production.read, writes need
/// production.write. Lifecycle: DRAFT → ACTIVE → ARCHIVED. Version is the
/// BILL version, not a row version.
/// </summary>
[Route("api/boms")]
public sealed class BomsController : ApiControllerBase
{
    private readonly ISender _sender;

    public BomsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<BomResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? fgSkuId = null, [FromQuery] int? version = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListBomsQuery(new PaginationParams(page, pageSize), fgSkuId, version, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<BomResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetBomByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("active")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<BomResponse>> GetActive(
        [FromQuery] Guid fgSkuId, CancellationToken ct)
    {
        var result = await _sender.Send(new GetActiveBomForSkuQuery(fgSkuId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<BomLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListBomLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<BomResponse>> Create([FromBody] CreateBomRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateBomCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<BomResponse>> AddLine(Guid id, [FromBody] AddBomLineRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new AddBomLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<BomResponse>> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveBomLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<BomResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateBomCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/archive")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<BomResponse>> Archive(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ArchiveBomCommand(id), ct);
        return ToActionResult(result);
    }
}
