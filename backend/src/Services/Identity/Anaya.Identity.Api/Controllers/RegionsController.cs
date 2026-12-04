using Anaya.Identity.Application.Commands.Regions;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Regions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Regions (geographic groupings of stores under one organisation). There is no
/// dedicated identity.regions.* permission code in the v1 catalog, so these
/// endpoints use identity.stores.manage — regions exist to group stores.
/// </summary>
[RequirePermission("identity.stores.manage")]
public sealed class RegionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public RegionsController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateRegionRequest(Guid OrganisationId, string Code, string Name);

    public sealed record UpdateRegionRequest(string Name);

    [HttpPost]
    public async Task<ActionResult<RegionDto>> Create([FromBody] CreateRegionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateRegionCommand(request.OrganisationId, request.Code, request.Name), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RegionDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetRegionQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<RegionDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListRegionsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RegionDto>> Update(Guid id, [FromBody] UpdateRegionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateRegionCommand(id, request.Name), ct);
        return ToActionResult(result);
    }
}
