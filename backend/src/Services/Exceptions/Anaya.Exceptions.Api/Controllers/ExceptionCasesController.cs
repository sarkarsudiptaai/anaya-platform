using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.ExceptionCases;
using Anaya.Exceptions.Application.Queries.CaseNotes;
using Anaya.Exceptions.Application.Queries.ExceptionCases;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Human-owned cases opened from anomalies or failures. Reads need
/// exceptions.read, writes need exceptions.write. Lifecycle: OPEN →
/// INVESTIGATING → RESOLVED → CLOSED. Only the title is editable, and
/// only while the case is being worked. Deleting is allowed only while
/// OPEN, before anyone has worked the case. Notes live under the case:
/// GET /api/exception-cases/{id}/notes.
/// </summary>
[Route("api/exception-cases")]
public sealed class ExceptionCasesController : ApiControllerBase
{
    private readonly ISender _sender;

    public ExceptionCasesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<ExceptionCaseResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? sourceType = null, [FromQuery] Guid? sourceId = null,
        [FromQuery] string? status = null, [FromQuery] Guid? assignedTo = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListExceptionCasesQuery(new PaginationParams(page, pageSize),
                sourceType, sourceId, status, assignedTo), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<ExceptionCaseResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetExceptionCaseByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/notes")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<CaseNoteResponse>>> ListNotes(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCaseNotesQuery(new PaginationParams(page, pageSize), id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> Create(
        [FromBody] CreateExceptionCaseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateExceptionCaseCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> Update(Guid id,
        [FromBody] UpdateExceptionCaseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateExceptionCaseCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/assign")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> Assign(Guid id,
        [FromBody] AssignExceptionCaseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AssignExceptionCaseCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start-investigation")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> StartInvestigation(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartInvestigationExceptionCaseCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/resolve")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> Resolve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ResolveExceptionCaseCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<ExceptionCaseResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseExceptionCaseCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteExceptionCaseCommand(id), ct);
        return ToActionResult(result);
    }
}
