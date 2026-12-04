using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.SupplierReturns;
using Anaya.Procurement.Application.Queries.SupplierReturns;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Supplier returns — goods sent back to a supplier, for example rejected stock
/// from a goods receipt. Reads need procurement.read, writes need
/// procurement.write. Lifecycle: DRAFT → APPROVED → COMPLETED.
/// </summary>
[Route("api/supplier-returns")]
public sealed class SupplierReturnsController : ApiControllerBase
{
    private readonly ISender _sender;

    public SupplierReturnsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<SupplierReturnResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? goodsReceiptId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSupplierReturnsQuery(new PaginationParams(page, pageSize), goodsReceiptId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<SupplierReturnResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSupplierReturnByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierReturnResponse>> Create([FromBody] CreateSupplierReturnRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSupplierReturnCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierReturnResponse>> Approve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ApproveSupplierReturnCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierReturnResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteSupplierReturnCommand(id), ct);
        return ToActionResult(result);
    }
}
