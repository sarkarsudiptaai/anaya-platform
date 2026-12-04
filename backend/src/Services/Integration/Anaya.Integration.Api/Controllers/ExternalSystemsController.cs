using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.ExternalSystems;
using Anaya.Integration.Application.Queries.ExternalSystems;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Registered third-party systems (one of the 7 external integration
/// points). Reads need integration.read, writes need integration.write.
/// A system is never edited into a different vendor: code and system type
/// are fixed at registration; only name and base URL change. No vendor is
/// named or configured here beyond what the caller supplies — external
/// integrations stay as placeholders.
/// </summary>
[Route("api/external-systems")]
public sealed class ExternalSystemsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ExternalSystemsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<ExternalSystemResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? systemType = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListExternalSystemsQuery(new PaginationParams(page, pageSize),
                systemType, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<ExternalSystemResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetExternalSystemByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExternalSystemResponse>> Create(
        [FromBody] CreateExternalSystemRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateExternalSystemCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExternalSystemResponse>> Update(Guid id,
        [FromBody] UpdateExternalSystemRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateExternalSystemCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExternalSystemResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateExternalSystemCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExternalSystemResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateExternalSystemCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteExternalSystemCommand(id), ct);
        return ToActionResult(result);
    }
}
