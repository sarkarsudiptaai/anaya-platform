using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.CaseNotes;
using Anaya.Exceptions.Application.Queries.CaseNotes;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Notes on an exception case. Reads need exceptions.read, writes need
/// exceptions.write. Notes are append-only — never edited, never deleted.
/// The author is the person who wrote the note, taken from the JWT sub
/// claim (the Procurement approver pattern), never from the request body.
/// Notes are listed under their case: GET /api/exception-cases/{id}/notes.
/// </summary>
[Route("api/case-notes")]
public sealed class CaseNotesController : ApiControllerBase
{
    private readonly ISender _sender;

    public CaseNotesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<CaseNoteResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCaseNoteByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<CaseNoteResponse>> Create(
        [FromBody] AddCaseNoteBodyRequest request, CancellationToken ct)
    {
        var author = CurrentUserId();
        if (author.IsFailure)
        {
            return ToActionResult(author);
        }

        var result = await _sender.Send(
            new AddCaseNoteCommand(new AddCaseNoteRequest(request.CaseId, author.Value, request.Note)), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>
    /// The client sends only the case and the note text; the author is the
    /// authenticated user (see the controller summary).
    /// </summary>
    public sealed record AddCaseNoteBodyRequest(Guid CaseId, string Note);
}
