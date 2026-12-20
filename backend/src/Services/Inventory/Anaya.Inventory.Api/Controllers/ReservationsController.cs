using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Depth;
using Anaya.Inventory.Application.Commands.Reservations;
using Anaya.Inventory.Application.Queries.Reservations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Stock held for a sale or order until it is completed or the hold runs out.
/// Reads need inventory.read, writes need inventory.write. First confirmed
/// reservation wins — the caller checks ATP before creating one. A reservation
/// is consumed by the sale, released when the order is cancelled, or expired
/// by the sweeper.
/// </summary>
[Route("api/reservations")]
public sealed class ReservationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReservationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<StockReservationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? sourceType = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReservationsQuery(new PaginationParams(page, pageSize), skuId, storeId, sourceType, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<StockReservationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReservationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockReservationResponse>> Create(
        [FromBody] CreateReservationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReservationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    // No qty = consume the whole remaining hold; ?qty= consumes partially
    // (split fulfilment) and the reservation stays ACTIVE until exhausted.
    [HttpPost("{id:guid}/consume")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockReservationResponse>> Consume(Guid id,
        [FromQuery] decimal? qty, CancellationToken ct)
    {
        var result = await _sender.Send(new ConsumeReservationCommand(id, qty), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/release")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockReservationResponse>> Release(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReleaseReservationCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/partial-release")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockReservationResponse>> PartialRelease(Guid id,
        [FromBody] PartialReleaseReservationRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(
            new PartialReleaseReservationCommand(id, request.Qty), ct));

    [HttpPost("expire")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<int>> Expire(CancellationToken ct)
    {
        var result = await _sender.Send(new ExpireReservationsCommand(), ct);
        return ToActionResult(result);
    }
}
