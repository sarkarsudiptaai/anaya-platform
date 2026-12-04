using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.B2bCustomers;
using Anaya.Orders.Application.Queries.B2bCustomers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// B2B customers: wholesale and franchise buyers, with a credit limit. Reads
/// need orders.read, writes need orders.write. Code is unique per tenant —
/// a duplicate returns 409. Blocking a customer holds their orders at the
/// credit gate (ATP-13); unblocking releases them. Deleting a customer with
/// orders or credit checks returns 409.
/// </summary>
[Route("api/b2b-customers")]
public sealed class B2bCustomersController : ApiControllerBase
{
    private readonly ISender _sender;

    public B2bCustomersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<B2bCustomerResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListB2bCustomersQuery(new PaginationParams(page, pageSize), status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<B2bCustomerResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetB2bCustomerByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<B2bCustomerResponse>> Create(
        [FromBody] CreateB2bCustomerRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateB2bCustomerCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<B2bCustomerResponse>> Update(Guid id,
        [FromBody] UpdateB2bCustomerRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateB2bCustomerCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteB2bCustomerCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/block")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<B2bCustomerResponse>> Block(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new BlockB2bCustomerCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/unblock")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<B2bCustomerResponse>> Unblock(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new UnblockB2bCustomerCommand(id), ct);
        return ToActionResult(result);
    }
}
