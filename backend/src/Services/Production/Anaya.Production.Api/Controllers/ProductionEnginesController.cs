using Anaya.Production.Application.Engines;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Slice 13 Production completion (S-E16.1–S-E16.4): MRP explosion,
/// routing/WIP, capacity board, subcontracting legs (17.8 unconfirmed —
/// standard shape), cost variance close, production actuals for Planning.
/// </summary>
[Route("api/engines")]
public sealed class ProductionEnginesController : ApiControllerBase
{
    private readonly ProductionEnginesService _service;
    public ProductionEnginesController(ProductionEnginesService service) => _service = service;

    [HttpPost("mrp")]
    [RequirePermission("production.read")]
    public async Task<IActionResult> Mrp([FromBody] MrpRequest request, CancellationToken ct) =>
        ToActionResult(await _service.MrpAsync(request, ct));

    [HttpPost("routing")]
    [RequirePermission("production.write")]
    public async Task<IActionResult> AddRouting(
        [FromBody] RoutingRequest request, CancellationToken ct) =>
        ToActionResult(await _service.AddRoutingAsync(request, ct));

    [HttpGet("routing/{workOrderId:guid}")]
    [RequirePermission("production.read")]
    public async Task<IActionResult> Routing(Guid workOrderId, CancellationToken ct) =>
        Ok(await _service.RoutingForWorkOrderAsync(workOrderId, ct));

    [HttpPost("routing/{id:guid}/progress")]
    [RequirePermission("production.write")]
    public async Task<IActionResult> Progress(Guid id,
        [FromBody] RoutingProgressRequest request, CancellationToken ct) =>
        ToActionResult(await _service.RoutingProgressAsync(id, request, ct));

    [HttpGet("capacity-board")]
    [RequirePermission("production.read")]
    public async Task<IActionResult> Capacity([FromQuery] decimal plannedQty = 100,
        [FromQuery] int workingDays = 5, CancellationToken ct = default) =>
        Ok(await _service.CapacityBoardAsync(plannedQty, workingDays, ct));

    [HttpPost("subcontract/{orderId:guid}/legs")]
    [RequirePermission("production.write")]
    public async Task<IActionResult> AddLeg(Guid orderId,
        [FromBody] SubcontractLegRequest request, CancellationToken ct) =>
        ToActionResult(await _service.AddSubcontractLegAsync(orderId, request, ct));

    [HttpGet("subcontract/{orderId:guid}/legs")]
    [RequirePermission("production.read")]
    public async Task<IActionResult> Legs(Guid orderId, CancellationToken ct) =>
        Ok(await _service.SubcontractLegsAsync(orderId, ct));

    [HttpPost("work-orders/{workOrderId:guid}/cost-variance")]
    [RequirePermission("production.costing.close")]
    public async Task<IActionResult> CostVariance(Guid workOrderId,
        [FromBody] CostVarianceRequest request, CancellationToken ct) =>
        ToActionResult(await _service.CostVarianceAsync(workOrderId, request, ct));

    [HttpPost("actuals")]
    [RequirePermission("production.write")]
    public async Task<IActionResult> Actual(
        [FromBody] ProductionActualRequest request, CancellationToken ct) =>
        ToActionResult(await _service.RecordActualAsync(request, ct));
}
