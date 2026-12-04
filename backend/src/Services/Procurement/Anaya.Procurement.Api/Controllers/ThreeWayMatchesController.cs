using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.ThreeWayMatches;
using Anaya.Procurement.Application.Queries.ThreeWayMatches;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Three-way matches — the result of matching a purchase order, goods receipt
/// and supplier invoice. Reads need procurement.read, writes need
/// procurement.write. A MISMATCH blocks payment until a person resolves it;
/// the resolver id comes from the authenticated user, never the body.
/// </summary>
[Route("api/three-way-matches")]
public sealed class ThreeWayMatchesController : ApiControllerBase
{
    private readonly ISender _sender;

    public ThreeWayMatchesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<ThreeWayMatchResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? purchaseOrderId = null, [FromQuery] Guid? invoiceId = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListThreeWayMatchesQuery(new PaginationParams(page, pageSize), purchaseOrderId, invoiceId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<ThreeWayMatchResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetThreeWayMatchByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/resolve")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<ThreeWayMatchResponse>> Resolve(Guid id, CancellationToken ct)
    {
        var resolver = CurrentUserId();
        if (resolver.IsFailure)
        {
            return ToActionResult(resolver);
        }

        var result = await _sender.Send(new ResolveThreeWayMismatchCommand(id, resolver.Value), ct);
        return ToActionResult(result);
    }
}
