using Anaya.Production.Application;
using Anaya.Production.Application.Commands.ProductionCosts;
using Anaya.Production.Application.Queries.ProductionCosts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Cost of one work order split into material, labour and overhead. One
/// cost record per work order; costing basis defaults to WEIGHTED_AVERAGE
/// (Gate G1). Reads need production.read, writes need production.write.
/// </summary>
[Route("api/production-costs")]
public sealed class ProductionCostsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ProductionCostsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<ProductionCostResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? costingBasis = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListProductionCostsQuery(new PaginationParams(page, pageSize), costingBasis), ct);
        return ToActionResult(result);
    }

    [HttpGet("by-work-order/{woId:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<ProductionCostResponse>> GetByWorkOrder(Guid woId, CancellationToken ct)
    {
        var result = await _sender.Send(new GetProductionCostByWorkOrderQuery(woId), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<ProductionCostResponse>> Record([FromBody] RecordProductionCostRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new RecordProductionCostCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(GetByWorkOrder), new { woId = result.Value!.WoId }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<ProductionCostResponse>> Update(Guid id, [FromBody] UpdateProductionCostRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateProductionCostCommand(id, request), ct);
        return ToActionResult(result);
    }
}
