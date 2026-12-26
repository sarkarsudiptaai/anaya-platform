using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Queries.Returns;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Returns.Api.Controllers;

/// <summary>
/// Returns: one return document, from receipt through inspection to a single
/// outcome (restocked, exchanged, refunded or disposed) and close. Reads need
/// returns.read, writes need returns.write. Lifecycle: RECEIVED →
/// UNDER_INSPECTION → RESTOCKED / EXCHANGED / REFUNDED / DISPOSED → CLOSED.
/// Returned goods sit in quarantine until inspected — a return is never
/// restocked on receipt alone, and this service never moves stock itself:
/// Inventory posts the stock back when it receives the outcome events.
/// A repeated idempotency key returns the original return; a duplicate
/// return number returns 409. There is no delete for returns — a return is a
/// financial document, and blocking/reversal goes through a new return.
/// </summary>
[Route("api/returns")]
public sealed class ReturnsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReturnsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<PagedResult<ReturnResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? sourceType = null, [FromQuery] Guid? sourceId = null,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? customerId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReturnsQuery(new PaginationParams(page, pageSize), sourceType,
                sourceId, storeId, customerId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<ReturnResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReturnByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<PagedResult<ReturnLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReturnLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> Create(
        [FromBody] CreateReturnRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReturnCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        if (result.IsReplay)
        {
            return Ok(result.Value);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnLineResponse>> AddLine(Guid id,
        [FromBody] AddReturnLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddReturnLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnLineResponse>> UpdateLine(Guid id, Guid lineId,
        [FromBody] UpdateReturnLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateReturnLineCommand(id, lineId, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveReturnLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start-inspection")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> StartInspection(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartInspectionCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-restocked")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> MarkRestocked(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkRestockedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-disposed")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> MarkDisposed(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkDisposedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelReturnCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ReturnResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseReturnCommand(id), ct);
        return ToActionResult(result);
    }
}
