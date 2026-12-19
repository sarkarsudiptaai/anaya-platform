using Anaya.Pos.Application;
using Anaya.Pos.Application.Queries.Audit;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Append-only sensitive-action audit log (Slice 3, S-E2.2): day
/// open/re-open/close/override, voids, conflict resolutions — both actors
/// recorded for overrides. Queryable by store and cashier; pos.audit.read.
/// </summary>
[Route("api/audit-log")]
public sealed class AuditLogController : ApiControllerBase
{
    private readonly ISender _sender;

    public AuditLogController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("pos.audit.read")]
    public async Task<ActionResult<PagedResult<PosAuditLogResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? actorId = null,
        [FromQuery] string? action = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListPosAuditLogQuery(
            new PaginationParams(page, pageSize), storeId, actorId, action, CurrentActor()), ct);
        return ToActionResult(result);
    }
}
