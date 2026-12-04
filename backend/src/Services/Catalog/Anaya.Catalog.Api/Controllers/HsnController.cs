using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.HsnMasters;
using Anaya.Catalog.Application.Queries.HsnMasters;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>
/// HSN masters. List needs catalog.read, create needs catalog.write. There is no
/// Get-by-id for HSN (v1 had none), so a create returns 201 with the list URL,
/// the same location the v1 minimal API returned.
/// </summary>
[Route("api/hsn")]
public sealed class HsnController : ApiControllerBase
{
    private readonly ISender _sender;

    public HsnController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<HsnMasterResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListHsnMastersQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<HsnMasterResponse>> Create([FromBody] CreateHsnMasterRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateHsnMasterCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(List), new { }, result.Value);
    }
}
