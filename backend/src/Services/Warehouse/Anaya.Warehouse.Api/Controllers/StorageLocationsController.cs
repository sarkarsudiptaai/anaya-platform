using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.StorageLocations;
using Anaya.Warehouse.Application.Queries.StorageLocations;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Warehouse.Api.Controllers;

/// <summary>
/// Storage locations inside a warehouse, grouped by zone, where stock is kept.
/// Reads need warehouse.read, writes need warehouse.write. A location code is
/// unique per (tenant, warehouse). Delete is guarded — a location still
/// referenced by a putaway or pick line returns 409.
/// </summary>
[Route("api/storage-locations")]
public sealed class StorageLocationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public StorageLocationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<StorageLocationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? warehouseId = null, [FromQuery] string? zone = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListStorageLocationsQuery(new PaginationParams(page, pageSize), warehouseId, zone), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<StorageLocationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetStorageLocationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StorageLocationResponse>> Create(
        [FromBody] CreateStorageLocationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateStorageLocationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<StorageLocationResponse>> Update(Guid id,
        [FromBody] UpdateStorageLocationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateStorageLocationCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteStorageLocationCommand(id), ct);
        return ToActionResult(result);
    }
}
