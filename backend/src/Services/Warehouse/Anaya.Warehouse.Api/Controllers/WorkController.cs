using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Work;
using MediatR;
using Microsoft.AspNetCore.Mvc;
namespace Anaya.Warehouse.Api.Controllers;
/// <summary>Slice 8 work generation + location balances + short-pick exceptions.</summary>
[Route("api/work")]
public sealed class WorkController : ApiControllerBase
{
    private readonly ISender _sender;
    public WorkController(ISender sender) => _sender = sender;

    [HttpPost("generate-putaway")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<GenerateWorkResponse>> GeneratePutaway(
        [FromBody] GeneratePutawayWorkRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GeneratePutawayWorkCommand(request), ct));

    [HttpPost("generate-pick")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<GenerateWorkResponse>> GeneratePick(
        [FromBody] GeneratePickWorkRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GeneratePickWorkCommand(request), ct));

    [HttpGet("location-balances")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<LocationReconciliationResponse>> LocationBalances(
        [FromQuery] Guid warehouseId, [FromQuery] Guid? skuId = null,
        [FromQuery] decimal? storePhysicalQty = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListLocationBalancesQuery(warehouseId, skuId, storePhysicalQty), ct));

    [HttpGet("short-pick-exceptions")]
    [RequirePermission("warehouse.read")]
    public async Task<ActionResult<IReadOnlyList<ShortPickExceptionResponse>>> ShortPicks(
        [FromQuery] string? status = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new ListShortPickExceptionsQuery(status), ct));

    [HttpPost("short-pick-exceptions/{id:guid}/resolve")]
    [RequirePermission("warehouse.write")]
    public async Task<ActionResult<ShortPickExceptionResponse>> ResolveShortPick(Guid id,
        [FromBody] ResolveShortPickRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(
            new ResolveShortPickExceptionCommand(id, request.Resolution), ct));
}
