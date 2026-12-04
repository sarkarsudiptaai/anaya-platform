using Anaya.GST.Application;
using Anaya.GST.Application.Commands.GstLedgerEntries;
using Anaya.GST.Application.Queries.GstLedgerEntries;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// GST ledger entries: the GST amounts (CGST/SGST/IGST and ITC claimed)
/// recorded per document. Reads need gst.read, writes need gst.write.
/// Entries are append-only — created through this API, never edited or
/// deleted. The ITC cap rule reads through these rows: an ITC claim may
/// not exceed what the ledger states for the document.
/// </summary>
[Route("api/gst-ledger-entries")]
public sealed class GstLedgerEntriesController : ApiControllerBase
{
    private readonly ISender _sender;

    public GstLedgerEntriesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<GstLedgerEntryResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? documentId = null, [FromQuery] string? documentType = null,
        [FromQuery] string? period = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListGstLedgerEntriesQuery(new PaginationParams(page, pageSize), documentId, documentType, period), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<GstLedgerEntryResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetGstLedgerEntryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<GstLedgerEntryResponse>> Create(
        [FromBody] CreateGstLedgerEntryRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateGstLedgerEntryCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
