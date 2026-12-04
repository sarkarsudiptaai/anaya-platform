using Anaya.GST.Application;
using Anaya.GST.Application.Commands.EWayBills;
using Anaya.GST.Application.Queries.EWayBills;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// E-way bills for goods movement. The document it travels with
/// (DocumentId + DocumentType, e.g. an invoice or a delivery) lives in
/// another service — plain uuids, no FK across services. Reads need
/// gst.read, writes need gst.write. Lifecycle: ACTIVE → EXPIRED or
/// CANCELLED; a recorded e-way bill is never edited. Expiry is a recorded
/// operator decision — no background expiry worker exists. Portal
/// generation is an external integration, placeholders only.
/// </summary>
[Route("api/e-way-bills")]
public sealed class EWayBillsController : ApiControllerBase
{
    private readonly ISender _sender;

    public EWayBillsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<EWayBillResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? documentType = null, [FromQuery] Guid? documentId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListEWayBillsQuery(new PaginationParams(page, pageSize), documentType, documentId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<EWayBillResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetEWayBillByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EWayBillResponse>> Create(
        [FromBody] CreateEWayBillRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateEWayBillCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EWayBillResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelEWayBillCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-expired")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EWayBillResponse>> MarkExpired(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkExpiredEWayBillCommand(id), ct);
        return ToActionResult(result);
    }
}
