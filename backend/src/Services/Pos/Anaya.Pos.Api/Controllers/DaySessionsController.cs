using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Queries.DaySessions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Day sessions: one open/close cycle per till per day. Reads need pos.read,
/// writes need pos.write. Lifecycle: OPEN → CLOSED. Opening emits
/// PosDaySessionOpened, closing emits PosDaySessionClosed (with counted vs
/// expected cash and the variance).
/// </summary>
[Route("api/day-sessions")]
public sealed class DaySessionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public DaySessionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<DaySessionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? tillId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListDaySessionsQuery(new PaginationParams(page, pageSize), storeId, tillId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<DaySessionResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetDaySessionByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("pos.write")]
    public async Task<ActionResult<DaySessionResponse>> Open(
        [FromBody] OpenDaySessionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new OpenDaySessionCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("pos.write")]
    public async Task<ActionResult<DaySessionResponse>> Close(Guid id,
        [FromBody] CloseDaySessionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseDaySessionCommand(id, request), ct);
        return ToActionResult(result);
    }
}
