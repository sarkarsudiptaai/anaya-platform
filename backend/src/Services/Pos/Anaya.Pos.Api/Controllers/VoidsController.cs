using Anaya.Pos.Application;
using Anaya.Pos.Application.Queries.Voids;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Voids: a voided sale is recorded, never deleted. Reads need pos.read.
/// Voids are created by voiding a sale (POST /api/sales/{id}/void); a void
/// needs approval (approved_by) — void/discount abuse is anomaly rule A02.
/// </summary>
[Route("api/voids")]
public sealed class VoidsController : ApiControllerBase
{
    private readonly ISender _sender;

    public VoidsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<VoidResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? saleId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListVoidsQuery(new PaginationParams(page, pageSize), saleId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<VoidResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetVoidByIdQuery(id), ct);
        return ToActionResult(result);
    }
}
