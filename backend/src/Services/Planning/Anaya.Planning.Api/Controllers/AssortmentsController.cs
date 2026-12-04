using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Assortments;
using Anaya.Planning.Application.Queries.Assortments;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Which SKUs are listed at which store, and from when. Reads need
/// planning.read, writes need planning.write. Lifecycle: LISTED ⇄ DELISTED.
/// One assortment per (store, SKU) per tenant.
/// </summary>
[Route("api/assortments")]
public sealed class AssortmentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AssortmentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<AssortmentResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? skuId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAssortmentsQuery(new PaginationParams(page, pageSize), storeId, skuId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<AssortmentResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAssortmentByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<AssortmentResponse>> Create(
        [FromBody] CreateAssortmentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateAssortmentCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<AssortmentResponse>> Update(Guid id,
        [FromBody] UpdateAssortmentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateAssortmentCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/delist")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<AssortmentResponse>> Delist(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DelistAssortmentCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/relist")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<AssortmentResponse>> Relist(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new RelistAssortmentCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteAssortmentCommand(id), ct);
        return ToActionResult(result);
    }
}
