using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.Suppliers;
using Anaya.Procurement.Application.Queries.Suppliers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Suppliers. Reads need procurement.read, writes need procurement.write.
/// Deactivation is a state change, not a delete: purchase orders keep pointing
/// at the supplier. Delete is guarded — an in-use supplier returns 409.
/// </summary>
[Route("api/suppliers")]
public sealed class SuppliersController : ApiControllerBase
{
    private readonly ISender _sender;

    public SuppliersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<SupplierResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSuppliersQuery(new PaginationParams(page, pageSize), search, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<SupplierResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSupplierByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierResponse>> Create([FromBody] CreateSupplierRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSupplierCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierResponse>> Update(Guid id, [FromBody] UpdateSupplierRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateSupplierCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateSupplierCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteSupplierCommand(id), ct);
        return ToActionResult(result);
    }
}
