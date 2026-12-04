using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.AnomalyEvents;
using Anaya.Exceptions.Application.Queries.AnomalyEvents;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Detected anomalies, one per rule hit (rules A01–A09). Reads need
/// exceptions.read, writes need exceptions.write. An anomaly is never
/// edited, only moved through its lifecycle: OPEN → INVESTIGATING →
/// RESOLVED, or OPEN/INVESTIGATING → DISMISSED. The rule code is a string
/// the detector supplies and the payload is the detector's JSON document.
/// </summary>
[Route("api/anomaly-events")]
public sealed class AnomalyEventsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AnomalyEventsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<AnomalyEventResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? ruleCode = null, [FromQuery] string? entityType = null,
        [FromQuery] Guid? entityId = null, [FromQuery] string? severity = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAnomalyEventsQuery(new PaginationParams(page, pageSize),
                ruleCode, entityType, entityId, severity, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<AnomalyEventResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAnomalyEventByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AnomalyEventResponse>> Create(
        [FromBody] CreateAnomalyEventRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateAnomalyEventCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/start-investigation")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AnomalyEventResponse>> StartInvestigation(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartInvestigationAnomalyEventCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/resolve")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AnomalyEventResponse>> Resolve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ResolveAnomalyEventCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/dismiss")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AnomalyEventResponse>> Dismiss(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DismissAnomalyEventCommand(id), ct);
        return ToActionResult(result);
    }
}
