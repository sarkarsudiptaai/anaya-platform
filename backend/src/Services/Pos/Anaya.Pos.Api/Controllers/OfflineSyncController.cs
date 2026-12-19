using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.OfflineSync;
using Anaya.Pos.Application.Queries.OfflineSync;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Offline sync queue: documents created offline wait here until the store is
/// back online (R3 OFF-01–OFF-10). Reads need pos.read, writes need pos.sync.write.
/// Lifecycle: QUEUED → SYNCED, FAILED (retryable), CONFLICT (a person decides;
/// server wins for masters, the charged price on a bill never changes).
/// Marking a document synced emits PosOfflineSyncCompleted; marking a conflict
/// emits PosSyncConflictRaised.
/// </summary>
[Route("api/offline-sync")]
public sealed class OfflineSyncController : ApiControllerBase
{
    private readonly ISender _sender;

    public OfflineSyncController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<OfflineSyncQueueResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? documentType = null,
        [FromQuery] Guid? documentId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListOfflineSyncQueueQuery(new PaginationParams(page, pageSize), status, documentType, documentId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetOfflineSyncQueueEntryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> Enqueue(
        [FromBody] EnqueueOfflineDocumentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new EnqueueOfflineDocumentCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/mark-synced")]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> MarkSynced(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOfflineSyncSyncedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-failed")]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> MarkFailed(Guid id,
        [FromBody] MarkOfflineSyncFailedRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOfflineSyncFailedCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-conflict")]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> MarkConflict(Guid id,
        [FromBody] MarkOfflineSyncConflictRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOfflineSyncConflictCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/retry")]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<OfflineSyncQueueResponse>> Retry(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new RetryOfflineSyncCommand(id), ct);
        return ToActionResult(result);
    }
}
