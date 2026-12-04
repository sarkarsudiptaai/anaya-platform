using Anaya.GST.Application;
using Anaya.GST.Application.Commands.Reconciliations;
using Anaya.GST.Application.Queries.Reconciliations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// Reconciliation runs: bank, GST and stock, per period. Reads need
/// gst.read, writes need gst.write. Lifecycle: OPEN → MATCHED or
/// DIFFERENCE; a run with a difference is resolved by a named person
/// (ResolvedBy comes from the JWT sub claim, the Procurement
/// approver/resolver pattern). No matching algorithm is invented — the
/// operator records the outcome; a zero difference is a match, not a
/// difference.
/// </summary>
[Route("api/reconciliations")]
public sealed class ReconciliationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReconciliationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<ReconciliationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? reconType = null, [FromQuery] string? period = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReconciliationsQuery(new PaginationParams(page, pageSize), reconType, period, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<ReconciliationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReconciliationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ReconciliationResponse>> Create(
        [FromBody] CreateReconciliationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReconciliationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/mark-matched")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ReconciliationResponse>> MarkMatched(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkMatchedReconciliationCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-difference")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ReconciliationResponse>> MarkDifference(Guid id,
        [FromBody] MarkDifferenceRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkDifferenceReconciliationCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/resolve")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ReconciliationResponse>> Resolve(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId.IsFailure)
        {
            return ToActionResult(userId);
        }

        var result = await _sender.Send(new ResolveReconciliationCommand(id, userId.Value), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteReconciliationCommand(id), ct);
        return ToActionResult(result);
    }
}
