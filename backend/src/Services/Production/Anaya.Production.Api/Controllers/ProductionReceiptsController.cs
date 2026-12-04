using Anaya.Production.Application;
using Anaya.Production.Application.Commands.ProductionReceipts;
using Anaya.Production.Application.Queries.ProductionReceipts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Finished goods received into stock from a work order. Reads need
/// production.read, writes need production.write.
/// </summary>
[Route("api/production-receipts")]
public sealed class ProductionReceiptsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ProductionReceiptsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<ProductionReceiptResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? woId = null, [FromQuery] Guid? fgSkuId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListProductionReceiptsQuery(new PaginationParams(page, pageSize), woId, fgSkuId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<ProductionReceiptResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetProductionReceiptByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<ProductionReceiptResponse>> Post([FromBody] PostProductionReceiptRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new PostProductionReceiptCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
