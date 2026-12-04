using Anaya.Production.Application;
using Anaya.Production.Application.Commands.WorkCentres;
using Anaya.Production.Application.Queries.WorkCentres;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Work centres where manufacturing happens. Reads need production.read,
/// writes need production.write. A work centre in use by a work order
/// cannot be deleted (guarded delete → 409).
/// </summary>
[Route("api/work-centres")]
public sealed class WorkCentresController : ApiControllerBase
{
    private readonly ISender _sender;

    public WorkCentresController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<WorkCentreResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListWorkCentresQuery(new PaginationParams(page, pageSize), search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<WorkCentreResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetWorkCentreByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkCentreResponse>> Create([FromBody] CreateWorkCentreRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateWorkCentreCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkCentreResponse>> Update(Guid id, [FromBody] UpdateWorkCentreRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateWorkCentreCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("production.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteWorkCentreCommand(id), ct);
        return ToActionResult(result);
    }
}
