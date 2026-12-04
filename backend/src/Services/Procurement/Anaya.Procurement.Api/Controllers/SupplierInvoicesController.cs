using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.SupplierInvoices;
using Anaya.Procurement.Application.Queries.SupplierInvoices;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Supplier invoices. Reads need procurement.read, writes need procurement.write.
/// Lifecycle: RECEIVED → MATCHED / MISMATCHED → APPROVED → PAID. Matching runs
/// the three-way match against the purchase order and goods receipt; a mismatch
/// blocks payment until a person resolves it. Matching creates a three-way
/// match resource, so it returns 201 pointing at it.
/// </summary>
[Route("api/supplier-invoices")]
public sealed class SupplierInvoicesController : ApiControllerBase
{
    private readonly ISender _sender;

    public SupplierInvoicesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<SupplierInvoiceResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? supplierId = null, [FromQuery] Guid? purchaseOrderId = null,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSupplierInvoicesQuery(new PaginationParams(page, pageSize), supplierId, purchaseOrderId, status, search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<SupplierInvoiceResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSupplierInvoiceByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierInvoiceResponse>> Create([FromBody] CreateSupplierInvoiceRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSupplierInvoiceCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierInvoiceResponse>> Approve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ApproveSupplierInvoiceCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-paid")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierInvoiceResponse>> MarkPaid(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkSupplierInvoicePaidCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/match")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<ThreeWayMatchResponse>> Match(Guid id,
        [FromBody] MatchSupplierInvoiceRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new MatchSupplierInvoiceCommand(id, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction("Get", "ThreeWayMatches", new { id = result.Value!.Id }, result.Value);
    }
}
