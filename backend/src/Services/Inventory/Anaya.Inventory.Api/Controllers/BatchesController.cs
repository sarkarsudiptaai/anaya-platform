using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Batches;
using Anaya.Inventory.Application.Queries.Batches;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Product batches for traceability. Reads need inventory.read, writes need
/// inventory.write. A batch's status moves ACTIVE → EXPIRED / RECALLED /
/// DISPOSED; the end states are terminal. Delete is guarded — a batch in use
/// by a ledger row returns 409.
/// </summary>
[Route("api/batches")]
public sealed class BatchesController : ApiControllerBase
{
    private readonly ISender _sender;

    public BatchesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<BatchResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListBatchesQuery(new PaginationParams(page, pageSize), skuId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<BatchResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetBatchByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<BatchResponse>> Create([FromBody] CreateBatchRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateBatchCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/status")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<BatchResponse>> UpdateStatus(Guid id,
        [FromBody] UpdateBatchStatusRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateBatchStatusCommand(id, request), ct);
        return ToActionResult(result);
    }

    /// <summary>S-E8.3 recall: marks RECALLED and quarantines batch stock everywhere.</summary>
    [HttpPost("{id:guid}/recall")]
    [RequirePermission("inventory.recall.manage")]
    public async Task<ActionResult<BatchResponse>> Recall(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(
            new UpdateBatchStatusCommand(id, new UpdateBatchStatusRequest("RECALLED")), ct));

    [HttpDelete("{id:guid}")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteBatchCommand(id), ct);
        return ToActionResult(result);
    }
}
