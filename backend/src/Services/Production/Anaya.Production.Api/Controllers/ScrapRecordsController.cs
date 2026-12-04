using Anaya.Production.Application;
using Anaya.Production.Application.Commands.ScrapRecords;
using Anaya.Production.Application.Queries.ScrapRecords;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Material scrapped during manufacturing. Reads need production.read,
/// writes need production.write.
/// </summary>
[Route("api/scrap-records")]
public sealed class ScrapRecordsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ScrapRecordsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<ScrapRecordResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? woId = null, [FromQuery] Guid? skuId = null,
        [FromQuery] string? reasonCode = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListScrapRecordsQuery(new PaginationParams(page, pageSize), woId, skuId, reasonCode), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<ScrapRecordResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetScrapRecordByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<ScrapRecordResponse>> Record([FromBody] RecordScrapRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new RecordScrapCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
