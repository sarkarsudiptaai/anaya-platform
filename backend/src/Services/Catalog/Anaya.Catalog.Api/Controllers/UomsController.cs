using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Uoms;
using Anaya.Catalog.Application.Queries.Uoms;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Units of measure. Reads need catalog.read, writes need catalog.write.</summary>
[Route("api/uoms")]
public sealed class UomsController : ApiControllerBase
{
    private readonly ISender _sender;

    public UomsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<UomResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListUomsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<UomResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetUomByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<UomResponse>> Create([FromBody] CreateUomRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateUomCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<UomResponse>> Update(Guid id, [FromBody] UpdateUomRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateUomCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteUomCommand(id), ct);
        return ToActionResult(result);
    }
}
