using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.Deliveries;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Queries.Deliveries;
using Anaya.Orders.Application.Queries.DeliveryCycle;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Deliveries: courier handover and delivery tracking for a fulfilment.
/// Reads need orders.read, writes need orders.write. Lifecycle: CREATED →
/// IN_TRANSIT → DELIVERED, FAILED from CREATED/IN_TRANSIT. Marking a delivery
/// delivered emits OrderDelivered.
/// </summary>
[Route("api/deliveries")]
public sealed class DeliveriesController : ApiControllerBase
{
    private readonly ISender _sender;

    public DeliveriesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<DeliveryResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? fulfilmentId = null, [FromQuery] string? courier = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListDeliveriesQuery(new PaginationParams(page, pageSize),
                fulfilmentId, courier, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<DeliveryResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetDeliveryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<DeliveryResponse>> Create(
        [FromBody] CreateDeliveryRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateDeliveryCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/in-transit")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<DeliveryResponse>> MarkInTransit(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkDeliveryInTransitCommand(id), ct);
        return ToActionResult(result);
    }

    // Slice 9 (S-E7.3): delivered requires POD evidence in the body.
    [HttpPost("{id:guid}/delivered")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> MarkDelivered(Guid id,
        [FromBody] PodRequest? pod, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkDeliveryDeliveredCommand(id, pod), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/failed")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> MarkFailed(Guid id,
        [FromBody] FailDeliveryRequest? request, CancellationToken ct)
    {
        var result = await _sender.Send(new FailDeliveryCommand(id,
            request ?? new FailDeliveryRequest("FAILED", null)), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/assign-rider")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> AssignRider(Guid id,
        [FromBody] AssignRiderRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new AssignRiderCommand(id, request), ct));

    [HttpPost("{id:guid}/out-for-delivery")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> OutForDelivery(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new MarkOutForDeliveryCommand(id), ct));

    [HttpPost("{id:guid}/pod-otp")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<PodOtpResponse>> IssuePodOtp(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new IssuePodOtpCommand(id), ct));

    [HttpPost("{id:guid}/rto")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> InitiateRto(Guid id,
        [FromBody] RtoRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new InitiateRtoCommand(id, request), ct));

    [HttpPost("{id:guid}/rto-received")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliveryResponse>> ReceiveRto(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new ReceiveRtoCommand(id), ct));

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<IReadOnlyList<DeliveryLineResponse>>> Lines(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new ListDeliveryLinesQuery(id), ct));

    [HttpPost("{id:guid}/cod-collection")]
    [RequirePermission("orders.settlement.write")]
    public async Task<ActionResult<CodCollectionResponse>> RecordCod(Guid id,
        [FromBody] RecordCodCollectionRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new RecordCodCollectionCommand(id, request), ct));
}
