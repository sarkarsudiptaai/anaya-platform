using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Inspections;
using Anaya.Returns.Application.Queries.Inspections;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Returns.Api.Controllers;

/// <summary>
/// Inspections: the decision on returned goods — RESTOCK, REFURBISH or
/// DISPOSE. No restock happens without an inspection row. An inspection
/// belongs to the return as a whole (the DDL carries no line reference) and
/// a return may carry several. REFURBISH sends the goods for refurbishment
/// and does not by itself move the return. Inspections are audit records —
/// never updated or deleted. Reads need returns.read, writes need
/// returns.write.
/// </summary>
[Route("api/returns/{returnId:guid}/inspections")]
public sealed class InspectionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public InspectionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<PagedResult<InspectionResponse>>> List(Guid returnId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery(Name = "result")] string? resultFilter = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListInspectionsQuery(returnId, new PaginationParams(page, pageSize),
                resultFilter), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<InspectionResponse>> Get(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new GetInspectionByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<InspectionResponse>> Create(Guid returnId,
        [FromBody] CreateInspectionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateInspectionCommand(returnId, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { returnId, id = result.Value!.Id }, result.Value);
    }
}
