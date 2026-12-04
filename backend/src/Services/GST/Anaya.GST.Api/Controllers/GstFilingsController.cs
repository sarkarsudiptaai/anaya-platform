using Anaya.GST.Application;
using Anaya.GST.Application.Commands.GstFilings;
using Anaya.GST.Application.Queries.GstFilings;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// GST return filings: one filing per (return type, period) — GSTR-1 or
/// GSTR-3B. Reads need gst.read, writes need gst.write. Lifecycle:
/// DRAFT → FILED; a FILED return is a submitted compliance record and is
/// never edited or deleted. The figures are as filed — this service records
/// the filing, it does not recompute the return from the ledger.
/// </summary>
[Route("api/gst-filings")]
public sealed class GstFilingsController : ApiControllerBase
{
    private readonly ISender _sender;

    public GstFilingsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<GstFilingResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? returnType = null, [FromQuery] string? period = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListGstFilingsQuery(new PaginationParams(page, pageSize), returnType, period, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<GstFilingResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetGstFilingByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<GstFilingResponse>> Create(
        [FromBody] CreateGstFilingRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateGstFilingCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<GstFilingResponse>> Update(Guid id,
        [FromBody] UpdateGstFilingRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateGstFilingCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/file")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<GstFilingResponse>> File(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new FileGstFilingCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteGstFilingCommand(id), ct);
        return ToActionResult(result);
    }
}
