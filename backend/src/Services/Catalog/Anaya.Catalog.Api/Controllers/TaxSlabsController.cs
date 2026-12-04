using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.TaxSlabs;
using Anaya.Catalog.Application.Queries.TaxSlabs;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Tax slabs. Reads need catalog.read, create needs catalog.write.</summary>
[Route("api/tax-slabs")]
public sealed class TaxSlabsController : ApiControllerBase
{
    private readonly ISender _sender;

    public TaxSlabsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<TaxSlabResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListTaxSlabsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<TaxSlabResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetTaxSlabByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<TaxSlabResponse>> Create([FromBody] CreateTaxSlabRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateTaxSlabCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
