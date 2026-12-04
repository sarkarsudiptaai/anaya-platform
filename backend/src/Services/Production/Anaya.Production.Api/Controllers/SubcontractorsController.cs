using Anaya.Production.Application;
using Anaya.Production.Application.Commands.Subcontractors;
using Anaya.Production.Application.Queries.Subcontractors;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Subcontractors — suppliers who make goods on our behalf. A subcontractor
/// must first exist as a supplier. Reads need production.read, writes need
/// production.write. Lifecycle: ACTIVE ↔ INACTIVE, or DELETE when unused.
/// </summary>
[Route("api/subcontractors")]
public sealed class SubcontractorsController : ApiControllerBase
{
    private readonly ISender _sender;

    public SubcontractorsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<SubcontractorResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSubcontractorsQuery(new PaginationParams(page, pageSize), status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<SubcontractorResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSubcontractorByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractorResponse>> Create([FromBody] CreateSubcontractorRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSubcontractorCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractorResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateSubcontractorCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractorResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateSubcontractorCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("production.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteSubcontractorCommand(id), ct);
        return ToActionResult(result);
    }
}
