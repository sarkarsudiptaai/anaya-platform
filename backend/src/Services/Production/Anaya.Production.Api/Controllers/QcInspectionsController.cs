using Anaya.Production.Application;
using Anaya.Production.Application.Commands.QcInspections;
using Anaya.Production.Application.Queries.QcInspections;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Quality check results against a work order, goods receipt or other
/// document. Reads need production.read, writes need production.write.
/// </summary>
[Route("api/qc-inspections")]
public sealed class QcInspectionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public QcInspectionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<QcInspectionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? referenceType = null, [FromQuery] Guid? referenceId = null,
        [FromQuery(Name = "result")] string? qcResult = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListQcInspectionsQuery(new PaginationParams(page, pageSize), referenceType, referenceId, qcResult), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<QcInspectionResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetQcInspectionByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<QcInspectionResponse>> Record([FromBody] RecordQcInspectionRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new RecordQcInspectionCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
