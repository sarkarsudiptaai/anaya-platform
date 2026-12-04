using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Warehouses;
using Anaya.Warehouse.Application.Queries.Warehouses;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Warehouse.Api.Controllers;

/// <summary>
/// Warehouses that hold stock for the stores they serve. Reads need
/// warehouse.read, writes need warehouse.write. A warehouse code is unique
/// per tenant. Delete is guarded — a warehouse still referenced by storage
/// locations, putaways or picks returns 409.
/// </summary>
[Route("api/warehouses")]
public sealed class WarehousesController : ApiControllerBase
{
    private readonly ISender _sender;

    public WarehousesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<PagedResult<WarehouseResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListWarehousesQuery(new PaginationParams(page, pageSize), storeId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<WarehouseResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetWarehouseByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<WarehouseResponse>> Create(
        [FromBody] CreateWarehouseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateWarehouseCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<WarehouseResponse>> Update(Guid id,
        [FromBody] UpdateWarehouseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateWarehouseCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteWarehouseCommand(id), ct);
        return ToActionResult(result);
    }
}
