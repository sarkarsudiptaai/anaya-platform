using Anaya.GST.Application;
using Anaya.GST.Application.Commands.EInvoices;
using Anaya.GST.Application.Queries.EInvoices;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// E-invoice records: the invoice itself lives in the sales service
/// (InvoiceId is a plain uuid, no FK across services). Reads need gst.read,
/// writes need gst.write. Lifecycle: GENERATED → CANCELLED; a cancelled
/// e-invoice stays cancelled. No live government-portal calls here — portal
/// generation is an external integration, placeholders only.
/// </summary>
[Route("api/e-invoices")]
public sealed class EInvoicesController : ApiControllerBase
{
    private readonly ISender _sender;

    public EInvoicesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<PagedResult<EInvoiceResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? invoiceId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListEInvoicesQuery(new PaginationParams(page, pageSize), invoiceId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<EInvoiceResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetEInvoiceByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EInvoiceResponse>> Create(
        [FromBody] CreateEInvoiceRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateEInvoiceCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EInvoiceResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelEInvoiceCommand(id), ct);
        return ToActionResult(result);
    }
}
