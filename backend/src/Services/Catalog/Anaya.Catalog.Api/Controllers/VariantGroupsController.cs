using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Variants;
using Anaya.Catalog.Application.Queries.Variants;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>
/// Variant groups and their SKU variants. Reads need catalog.read, writes need
/// catalog.write. There is no Get-by-id for a variant group (v1 had none), so a
/// group create returns 201 with the group's own URL, the same location the v1
/// minimal API returned; a variant create points at the group's variant list.
/// </summary>
[Route("api/variant-groups")]
public sealed class VariantGroupsController : ApiControllerBase
{
    private readonly ISender _sender;

    public VariantGroupsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<VariantGroupResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListVariantGroupsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<VariantGroupResponse>> CreateGroup(
        [FromBody] CreateVariantGroupRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateVariantGroupCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return Created($"/api/variant-groups/{result.Value!.Id}", result.Value);
    }

    [HttpGet("{id:guid}/variants")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<SkuVariantResponse>>> ListVariants(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSkuVariantsQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/variants")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuVariantResponse>> CreateVariant(Guid id,
        [FromBody] CreateSkuVariantRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSkuVariantCommand(id, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(ListVariants), new { id }, result.Value);
    }
}
