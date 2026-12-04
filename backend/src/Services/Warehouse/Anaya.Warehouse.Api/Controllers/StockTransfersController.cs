using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.StockTransfers;
using Anaya.Warehouse.Application.Queries.StockTransfers;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Warehouse.Api.Controllers;

/// <summary>
/// Stock transfers between stores. Reads need warehouse.read, writes need
/// warehouse.write. Lifecycle: DRAFT → IN_TRANSIT → RECEIVED, CANCELLED from
/// DRAFT / IN_TRANSIT. Stock leaves the source only when the transfer is
/// received at the destination. Dispatch emits
/// WarehouseStockTransferDispatched, receipt emits
/// WarehouseStockTransferReceived. A repeated idempotency key returns the
/// original transfer instead of moving the stock twice.
/// </summary>
[Route("api/stock-transfers")]
public sealed class StockTransfersController : ApiControllerBase
{
    private readonly ISender _sender;

    public StockTransfersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<StockTransferResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? fromStoreId = null, [FromQuery] Guid? toStoreId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListStockTransfersQuery(new PaginationParams(page, pageSize), fromStoreId, toStoreId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<StockTransferResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetStockTransferByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<StockTransferLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListStockTransferLinesQuery(new PaginationParams(page, pageSize), id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StockTransferResponse>> Create(
        [FromBody] CreateStockTransferRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateStockTransferCommand(request), ct);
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

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StockTransferLineResponse>> AddLine(Guid id,
        [FromBody] AddStockTransferLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddStockTransferLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveStockTransferLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/dispatch")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StockTransferResponse>> Dispatch(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DispatchStockTransferCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/receive")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StockTransferResponse>> Receive(Guid id,
        [FromBody] ReceiveStockTransferRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ReceiveStockTransferCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StockTransferResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelStockTransferCommand(id), ct);
        return ToActionResult(result);
    }
}
