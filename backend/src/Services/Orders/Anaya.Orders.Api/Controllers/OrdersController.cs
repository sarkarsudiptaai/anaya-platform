using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.Orders;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Queries.DeliveryCycle;
using Anaya.Orders.Application.Queries.Orders;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Orders: one customer order across any channel. Reads need orders.read,
/// writes need orders.write. Lifecycle: DRAFT → CONFIRMED → ALLOCATED →
/// PICKED → PACKED → DISPATCHED → DELIVERED → CLOSED, CANCELLED. Confirming
/// emits OrderConfirmed with its lines (so Inventory can reserve stock and
/// Warehouse can pick); cancelling emits OrderCancelled. A repeated
/// idempotency key returns the original order instead of creating a second
/// one; a duplicate order number returns 409.
/// </summary>
[Route("api/orders")]
public sealed class OrdersController : ApiControllerBase
{
    private readonly ISender _sender;

    public OrdersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<OrderResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? channelId = null, [FromQuery] Guid? b2bCustomerId = null,
        [FromQuery] Guid? customerId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListOrdersQuery(new PaginationParams(page, pageSize), channelId,
                b2bCustomerId, customerId, storeId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<OrderResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetOrderByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<OrderLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListOrderLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> Create(
        [FromBody] CreateOrderRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateOrderCommand(request), ct);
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
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderLineResponse>> AddLine(Guid id,
        [FromBody] AddOrderLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddOrderLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveOrderLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/confirm")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> Confirm(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ConfirmOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/allocate")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> Allocate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new AllocateOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/picked")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> MarkPicked(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOrderPickedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/packed")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> MarkPacked(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOrderPackedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/dispatched")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> MarkDispatched(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOrderDispatchedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/delivered")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> MarkDelivered(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOrderDeliveredCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseOrderCommand(id), ct);
        return ToActionResult(result);
    }

    // ---- Slice 9 (E7) ----
    [HttpPost("{id:guid}/delivery-details")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<OrderResponse>> SetDeliveryDetails(Guid id,
        [FromBody] SetDeliveryDetailsRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new SetDeliveryDetailsCommand(id, request), ct));

    [HttpPost("{id:guid}/invoice")]
    [RequirePermission("orders.billing.write")]
    public async Task<ActionResult<OrderInvoiceResponse>> GenerateInvoice(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GenerateOrderInvoiceCommand(id), ct));

    [HttpGet("{id:guid}/invoice")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<OrderInvoiceResponse>> GetInvoice(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GetOrderInvoiceQuery(id), ct));

    [HttpGet("{id:guid}/tracking")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<OrderTrackingResponse>> Tracking(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GetOrderTrackingQuery(id), ct));

    [HttpGet("{id:guid}/notifications")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<IReadOnlyList<NotificationLogResponse>>> Notifications(
        Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new ListNotificationLogsQuery(id), ct));

    [HttpPost("{id:guid}/allocate-partial")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> AllocatePartial(Guid id,
        [FromBody] AllocatePartialRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new AllocatePartialOrderCommand(id, request), ct));

    [HttpPost("{id:guid}/lines/{lineId:guid}/substitute")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderLineResponse>> Substitute(Guid id, Guid lineId,
        [FromBody] SubstituteLineRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new SubstituteOrderLineCommand(id, lineId, request), ct));

    [HttpPost("{id:guid}/cancel-after-pick")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> CancelAfterPick(Guid id,
        [FromBody] CancelAfterPickRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new CancelOrderAfterPickCommand(id, request), ct));

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<OrderResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelOrderCommand(id), ct);
        return ToActionResult(result);
    }
}
