using Anaya.GST.Application;
using Anaya.GST.Application.Commands.ItcClaims;
using Anaya.GST.Application.Queries.ItcClaims;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// Input tax credit claims against supplier invoices (the invoice lives in
/// the procurement service — SupplierInvoiceId is a plain uuid, no FK
/// across services). Reads need gst.read, writes need gst.write. Lifecycle:
/// CLAIMED → REVERSED. The cap rule: already-claimed + new amount may not
/// exceed what the GST ledger states for the document (400 when it does).
/// </summary>
[Route("api/itc-claims")]
public sealed class ItcClaimsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ItcClaimsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<ItcClaimResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? supplierInvoiceId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListItcClaimsQuery(new PaginationParams(page, pageSize), supplierInvoiceId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<ItcClaimResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetItcClaimByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ItcClaimResponse>> Create(
        [FromBody] CreateItcClaimRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateItcClaimCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/reverse")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<ItcClaimResponse>> Reverse(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReverseItcClaimCommand(id), ct);
        return ToActionResult(result);
    }
}
