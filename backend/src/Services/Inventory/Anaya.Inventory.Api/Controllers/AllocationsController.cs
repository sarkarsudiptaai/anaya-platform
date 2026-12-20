using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Allocations;
using Anaya.Inventory.Application.Commands.Depth;
using Anaya.Inventory.Application.Queries.Allocations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Stock allocated from one store or warehouse to another store or sales
/// channel, checked against available stock. Reads need inventory.read, writes
/// need inventory.write. Lifecycle: DRAFT → APPROVED → COMPLETED, CANCELLED
/// from DRAFT or APPROVED. Completing an allocation ships it: the hold lifts
/// and the stock leaves physically.
/// </summary>
[Route("api/allocations")]
public sealed class AllocationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AllocationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<StockAllocationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? fromStoreId = null,
        [FromQuery] Guid? toStoreId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAllocationsQuery(new PaginationParams(page, pageSize), skuId, fromStoreId, toStoreId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<StockAllocationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAllocationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> Create(
        [FromBody] CreateAllocationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateAllocationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> Approve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ApproveAllocationCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteAllocationCommand(id), ct);
        return ToActionResult(result);
    }

    /// <summary>Slice 8: dispatch = /complete semantics; receipt confirmation below.</summary>
    [HttpPost("{id:guid}/dispatch")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> Dispatch(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new CompleteAllocationCommand(id), ct));

    [HttpPost("{id:guid}/confirm-receipt")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> ConfirmReceipt(Guid id,
        [FromBody] ConfirmAllocationReceiptRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(
            new ConfirmAllocationReceiptCommand(id, request.QtyReceived), ct));

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAllocationResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelAllocationCommand(id), ct);
        return ToActionResult(result);
    }
}
