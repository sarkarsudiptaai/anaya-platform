using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.SyncConflicts;
using Anaya.Pos.Application.Queries.SyncConflicts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Sync conflicts: where local and server copies disagree, a person decides.
/// Reads need pos.read; create needs pos.sync.write; resolve needs
/// pos.sync.resolve. Lifecycle: OPEN → RESOLVED.
/// Server wins for masters; the charged price on a bill never changes.
/// Creating a conflict emits PosSyncConflictRaised.
/// </summary>
[Route("api/sync-conflicts")]
public sealed class SyncConflictsController : ApiControllerBase
{
    private readonly ISender _sender;
    private readonly ApproverTokenValidator _approver;

    public SyncConflictsController(ISender sender, ApproverTokenValidator approver)
    {
        _sender = sender;
        _approver = approver;
    }

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<SyncConflictResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? documentType = null,
        [FromQuery] Guid? documentId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSyncConflictsQuery(new PaginationParams(page, pageSize), status, documentType, documentId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<SyncConflictResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSyncConflictByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("pos.sync.write")]
    public async Task<ActionResult<SyncConflictResponse>> Create(
        [FromBody] CreateSyncConflictRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSyncConflictCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/resolve")]
    [RequirePermission("pos.sync.resolve")]
    public async Task<ActionResult<SyncConflictResponse>> Resolve(Guid id,
        [FromBody] ResolveSyncConflictRequest request, CancellationToken ct)
    {
        // REVERSE_SALE needs the manager step-up token (S-E4.3), same as voids.
        var approver = Approver(_approver);
        if (approver.IsFailure)
        {
            return ToErrorResult(approver.Error!);
        }
        var result = await _sender.Send(
            new ResolveSyncConflictCommand(id, request, CurrentActor(),
                approver.Value), ct);
        return ToActionResult(result);
    }
}
