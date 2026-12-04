using Anaya.Production.Application;
using Anaya.Production.Application.Commands.RawMaterialIssues;
using Anaya.Production.Application.Queries.RawMaterialIssues;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Raw materials issued from stock to a work order. Reads need
/// production.read, writes need production.write.
/// </summary>
[Route("api/raw-material-issues")]
public sealed class RawMaterialIssuesController : ApiControllerBase
{
    private readonly ISender _sender;

    public RawMaterialIssuesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<RawMaterialIssueResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? woId = null, [FromQuery] Guid? rawSkuId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListRawMaterialIssuesQuery(new PaginationParams(page, pageSize), woId, rawSkuId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<RawMaterialIssueResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetRawMaterialIssueByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<RawMaterialIssueResponse>> Issue([FromBody] IssueRawMaterialRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new IssueRawMaterialCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
