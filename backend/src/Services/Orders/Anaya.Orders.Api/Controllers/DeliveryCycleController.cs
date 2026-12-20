using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Queries.DeliveryCycle;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Slice 9 delivery setup + settlement + pickup + channel ingestion.
/// Reads orders.read; billing orders.billing.write; delivery
/// orders.delivery.write; settlement orders.settlement.write and
/// approval orders.settlement.approve (maker-checker, JWT actor).
/// Legacy orders.write implies billing/delivery writes only.
/// </summary>
[Route("api/delivery-setup")]
public sealed class DeliverySetupController : ApiControllerBase
{
    private readonly ISender _sender;
    public DeliverySetupController(ISender sender) => _sender = sender;

    [HttpGet("slots")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<DeliverySlotResponse>>> ListSlots(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListDeliverySlotsQuery(new PaginationParams(page, pageSize), storeId), ct));

    [HttpPost("slots")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<DeliverySlotResponse>> CreateSlot(
        [FromBody] CreateDeliverySlotRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateDeliverySlotCommand(request), ct);
        return result.IsFailure ? ToActionResult(result)
            : CreatedAtAction(nameof(ListSlots), null, result.Value);
    }

    [HttpGet("serviceable-areas")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<ServiceableAreaResponse>>> ListAreas(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListServiceableAreasQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost("serviceable-areas")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<ServiceableAreaResponse>> CreateArea(
        [FromBody] CreateServiceableAreaRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateServiceableAreaCommand(request), ct);
        return result.IsFailure ? ToActionResult(result)
            : CreatedAtAction(nameof(ListAreas), null, result.Value);
    }

    [HttpGet("charge-rules")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<DeliveryChargeRuleResponse>>> ListRules(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListDeliveryChargeRulesQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost("charge-rules")]
    [RequirePermission("orders.billing.write")]
    public async Task<ActionResult<DeliveryChargeRuleResponse>> CreateRule(
        [FromBody] CreateDeliveryChargeRuleRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateDeliveryChargeRuleCommand(request), ct);
        return result.IsFailure ? ToActionResult(result)
            : CreatedAtAction(nameof(ListRules), null, result.Value);
    }
}

[Route("api/settlements")]
public sealed class SettlementsController : ApiControllerBase
{
    private readonly ISender _sender;
    public SettlementsController(ISender sender) => _sender = sender;

    [HttpGet("cod-collections")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<CodCollectionResponse>>> ListCod(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListCodCollectionsQuery(new PaginationParams(page, pageSize), status), ct));

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<CourierSettlementResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListCourierSettlementsQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost]
    [RequirePermission("orders.settlement.write")]
    public async Task<ActionResult<CourierSettlementResponse>> Create(
        [FromBody] CreateCourierSettlementRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCourierSettlementCommand(request), ct);
        return result.IsFailure ? ToActionResult(result)
            : CreatedAtAction(nameof(List), null, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("orders.settlement.approve")]
    public async Task<ActionResult<CourierSettlementResponse>> Approve(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new ApproveCourierSettlementCommand(id), ct));
}

[Route("api/pickups")]
public sealed class PickupsController : ApiControllerBase
{
    private readonly ISender _sender;
    public PickupsController(ISender sender) => _sender = sender;

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<PickupRequestResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListPickupRequestsQuery(new PaginationParams(page, pageSize), status), ct));

    [HttpPost]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<PickupRequestResponse>> Create(
        [FromBody] CreatePickupRequestRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePickupRequestCommand(request), ct);
        return result.IsFailure ? ToActionResult(result)
            : CreatedAtAction(nameof(List), null, result.Value);
    }

    [HttpPost("{id:guid}/picked-up")]
    [RequirePermission("orders.delivery.write")]
    public async Task<ActionResult<PickupRequestResponse>> PickedUp(Guid id, CancellationToken ct)
        => ToActionResult(await _sender.Send(new MarkPickupPickedUpCommand(id), ct));
}

[Route("api/channel-imports")]
public sealed class ChannelImportsController : ApiControllerBase
{
    private readonly ISender _sender;
    public ChannelImportsController(ISender sender) => _sender = sender;

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<ChannelOrderImportResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListChannelImportsQuery(new PaginationParams(page, pageSize), status), ct));

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<ChannelOrderImportResponse>> Import(
        [FromBody] ChannelImportRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ImportChannelOrderCommand(request), ct);
        if (result.IsFailure) return ToActionResult(result);
        return result.IsReplay ? Ok(result.Value)
            : CreatedAtAction(nameof(List), null, result.Value);
    }
}
