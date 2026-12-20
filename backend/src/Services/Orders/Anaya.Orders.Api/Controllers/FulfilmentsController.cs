using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.Fulfilments;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Queries.DeliveryCycle;
using Anaya.Orders.Application.Queries.Fulfilments;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Fulfilments: picking, packing and dispatch of an order (Process T). Reads
/// need orders.read, writes need orders.write. Lifecycle: DRAFT → PICKED →
/// PACKED → DISPATCHED → DELIVERED, CANCELLED from DRAFT. Dispatching emits
/// OrderFulfilmentDispatched with its lines. Lines are never edited — removed
/// and re-added.
/// </summary>
[Route("api/fulfilments")]
public sealed class FulfilmentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public FulfilmentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<FulfilmentResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? orderId = null, [FromQuery] Guid? warehouseId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListFulfilmentsQuery(new PaginationParams(page, pageSize),
                orderId, warehouseId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<FulfilmentResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetFulfilmentByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<FulfilmentLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListFulfilmentLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> Create(
        [FromBody] CreateFulfilmentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateFulfilmentCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentLineResponse>> AddLine(Guid id,
        [FromBody] AddFulfilmentLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddFulfilmentLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveFulfilmentLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/picked")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> MarkPicked(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkFulfilmentPickedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/packed")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> MarkPacked(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkFulfilmentPackedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/dispatch")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> Dispatch(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DispatchFulfilmentCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/delivered")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> MarkDelivered(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkFulfilmentDeliveredCommand(id), ct);
        return ToActionResult(result);
    }

    // Slice 9 (S-E7.6/S-E7.7): pick/pack record + dispatch documentation.
    [HttpPost("{id:guid}/record-pick")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<FulfilmentResponse>> RecordPick(Guid id,
        [FromBody] RecordPickRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new RecordPickCommand(id, request), ct));

    [HttpPost("{id:guid}/record-pack")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<FulfilmentResponse>> RecordPack(Guid id,
        [FromBody] RecordPackRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new RecordPackCommand(id, request), ct));

    [HttpPost("{id:guid}/dispatch-document")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DispatchDocumentResponse>> DispatchDocument(Guid id,
        [FromBody] CreateDispatchDocumentRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new CreateDispatchDocumentCommand(id, request), ct));

    [HttpGet("{id:guid}/dispatch-document")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<DispatchDocumentResponse>> GetDispatchDocument(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GetDispatchDocumentQuery(id), ct));

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<FulfilmentResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelFulfilmentCommand(id), ct);
        return ToActionResult(result);
    }
}
