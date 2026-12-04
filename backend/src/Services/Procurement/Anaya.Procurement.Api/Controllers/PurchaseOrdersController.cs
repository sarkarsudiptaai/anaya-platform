using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.PurchaseOrders;
using Anaya.Procurement.Application.Queries.PurchaseOrders;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Purchase orders. Reads need procurement.read, writes need procurement.write.
/// Lifecycle: DRAFT → (approve records who approved, still DRAFT) → SENT →
/// PARTIALLY_RECEIVED → RECEIVED → CLOSED, or CANCELLED from DRAFT/SENT.
/// Approval takes the approver id from the authenticated user, never the body.
/// </summary>
[Route("api/purchase-orders")]
public sealed class PurchaseOrdersController : ApiControllerBase
{
    private readonly ISender _sender;

    public PurchaseOrdersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<PurchaseOrderResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? supplierId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPurchaseOrdersQuery(new PaginationParams(page, pageSize), supplierId, storeId, status, search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PurchaseOrderResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPurchaseOrderByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Create([FromBody] CreatePurchaseOrderRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePurchaseOrderCommand(request), ct);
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
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Update(Guid id, [FromBody] UpdatePurchaseOrderRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdatePurchaseOrderCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Approve(Guid id, CancellationToken ct)
    {
        var approver = CurrentUserId();
        if (approver.IsFailure)
        {
            return ToActionResult(approver);
        }

        var result = await _sender.Send(new ApprovePurchaseOrderCommand(id, approver.Value), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/submit")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Submit(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SubmitPurchaseOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelPurchaseOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PurchaseOrderResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ClosePurchaseOrderCommand(id), ct);
        return ToActionResult(result);
    }
}
