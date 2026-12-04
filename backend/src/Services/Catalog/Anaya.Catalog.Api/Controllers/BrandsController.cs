using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Brands;
using Anaya.Catalog.Application.Queries.Brands;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Brands. Reads need catalog.read, writes need catalog.write.</summary>
[Route("api/brands")]
public sealed class BrandsController : ApiControllerBase
{
    private readonly ISender _sender;

    public BrandsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<BrandResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListBrandsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<BrandResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetBrandByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<BrandResponse>> Create([FromBody] CreateBrandRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateBrandCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<BrandResponse>> Update(Guid id, [FromBody] UpdateBrandRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateBrandCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteBrandCommand(id), ct);
        return ToActionResult(result);
    }
}
