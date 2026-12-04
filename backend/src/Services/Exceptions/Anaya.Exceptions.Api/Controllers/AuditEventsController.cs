using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.AuditEvents;
using Anaya.Exceptions.Application.Queries.AuditEvents;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Append-only audit trail (RQ-53): who did what to which record. Reads
/// need exceptions.read, writes need exceptions.write. Rows are never
/// changed, only added — there is no update or delete. The actor is the
/// caller-supplied id (an audit row can record a system actor, not only
/// the authenticated user), and the before/after payloads are the caller's
/// JSON documents.
/// </summary>
[Route("api/audit-events")]
public sealed class AuditEventsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AuditEventsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<AuditEventResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? actorId = null, [FromQuery] string? action = null,
        [FromQuery] string? entityType = null, [FromQuery] Guid? entityId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAuditEventsQuery(new PaginationParams(page, pageSize),
                actorId, action, entityType, entityId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<AuditEventResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAuditEventByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AuditEventResponse>> Record(
        [FromBody] RecordAuditEventRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RecordAuditEventCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
