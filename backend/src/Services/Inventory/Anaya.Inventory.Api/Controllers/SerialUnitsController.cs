using Anaya.Inventory.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>Slice C serial register. Reads inventory.read, writes
/// inventory.write (same gate as stock adjustments).</summary>
[Route("api/serial-units")]
public sealed class SerialUnitsController(ISender sender) : ApiControllerBase
{
    public sealed record RegisterRequest(Guid SkuId, string SerialNumber,
        Guid? StoreId, Guid? BatchId, Guid? LocationId, string? Reference);
    public sealed record TransitionRequest(string Status, Guid? StoreId,
        Guid? LocationId, string? Reference);

    [HttpGet, RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<SerialUnitDto>>> List(
        [FromQuery] string? search, [FromQuery] string? status,
        [FromQuery] Guid? skuId, [FromQuery] Guid? storeId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => ToActionResult(await sender.Send(
            new ListSerialUnitsQuery(search, status, skuId, storeId, page, pageSize), ct));

    [HttpGet("by-serial/{serialNumber}"), RequirePermission("inventory.read")]
    public async Task<ActionResult<SerialUnitDto>> BySerial(string serialNumber,
        CancellationToken ct)
        => ToActionResult(await sender.Send(new GetSerialUnitQuery(serialNumber), ct));

    [HttpPost, RequirePermission("inventory.write")]
    public async Task<ActionResult<SerialUnitDto>> Register(
        [FromBody] RegisterRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new RegisterSerialUnitCommand(
            r.SkuId, r.SerialNumber, r.StoreId, r.BatchId, r.LocationId, r.Reference), ct));

    [HttpPost("{id:guid}/transition"), RequirePermission("inventory.write")]
    public async Task<ActionResult<SerialUnitDto>> Transition(Guid id,
        [FromBody] TransitionRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new TransitionSerialUnitCommand(
            id, r.Status, r.StoreId, r.LocationId, r.Reference), ct));
}
