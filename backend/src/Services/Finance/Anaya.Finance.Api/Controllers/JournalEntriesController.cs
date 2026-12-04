using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.JournalEntries;
using Anaya.Finance.Application.Queries.JournalEntries;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Journal entries: double-entry postings, money only (Inventory's ledger is
/// quantities-only; the two never mix in one row). Reads need finance.read,
/// writes need finance.write. Lifecycle: DRAFT → POSTED → REVERSED. A posted
/// entry is never edited or deleted — a correction is a new reversing entry
/// with SourceType "JOURNAL_REVERSAL" and SourceId = the original entry id.
/// The balance rule (Σ debit = Σ credit) is enforced in the handlers; a line
/// is never both debit and credit. A repeated idempotency key returns the
/// original entry (200, not 201); a duplicate entry number returns 409.
/// DRAFT creation emits no event — an entry is internal until it is posted.
/// </summary>
[Route("api/journal-entries")]
public sealed class JournalEntriesController : ApiControllerBase
{
    private readonly ISender _sender;

    public JournalEntriesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<JournalEntryResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? sourceType = null,
        [FromQuery] Guid? sourceId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListJournalEntriesQuery(new PaginationParams(page, pageSize), status,
                sourceType, sourceId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<JournalEntryResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetJournalEntryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<JournalLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListJournalLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<JournalEntryResponse>> Create(
        [FromBody] CreateJournalEntryRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateJournalEntryCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        if (result.IsReplay)
        {
            return Ok(result.Value);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<JournalEntryResponse>> Update(Guid id,
        [FromBody] UpdateJournalEntryRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateJournalEntryCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<JournalLineResponse>> AddLine(Guid id,
        [FromBody] AddJournalLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddJournalLineCommand(id, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(ListLines), new { id }, result.Value);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveJournalLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/post")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<JournalEntryResponse>> Post(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new PostJournalEntryCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reverse")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<JournalEntryResponse>> Reverse(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReverseJournalEntryCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteJournalEntryCommand(id), ct);
        return ToActionResult(result);
    }
}
