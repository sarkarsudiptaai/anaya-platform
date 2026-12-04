using Anaya.Production.Application;
using Anaya.Production.Application.Commands.ByProducts;
using Anaya.Production.Application.Queries.ByProducts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// By-products made alongside the main finished product. Reads need
/// production.read, writes need production.write.
/// </summary>
[Route("api/by-products")]
public sealed class ByProductsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ByProductsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<ByProductResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? woId = null, [FromQuery] Guid? skuId = null,
        [FromQuery] string? disposal = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListByProductsQuery(new PaginationParams(page, pageSize), woId, skuId, disposal), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<ByProductResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetByProductByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<ByProductResponse>> Record([FromBody] RecordByProductRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new RecordByProductCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
