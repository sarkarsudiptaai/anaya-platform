using Anaya.Identity.Application.Commands.Stores;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Stores;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>Stores (head office, retail store, or warehouse). Needs identity.stores.manage.</summary>
public sealed class StoresController : ApiControllerBase
{
    private readonly ISender _sender;

    public StoresController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateStoreRequest(Guid? RegionId, string Code, string Name, string StoreType);

    public sealed record UpdateStoreRequest(string Name, Guid? RegionId, string StoreType);

    [HttpPost]
    [RequirePermission("identity.stores.manage")]
    public async Task<ActionResult<StoreDto>> Create([FromBody] CreateStoreRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateStoreCommand(request.RegionId, request.Code, request.Name, request.StoreType), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StoreDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetStoreQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<StoreDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListStoresQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [RequirePermission("identity.stores.manage")]
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<StoreDto>> Update(Guid id, [FromBody] UpdateStoreRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateStoreCommand(id, request.Name, request.RegionId, request.StoreType), ct);
        return ToActionResult(result);
    }
}
