using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Queries.CustomerAddresses;
using Anaya.Customer.Application.Queries.Customers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Customers: the retail (B2C) customer master — one row per customer,
/// identified by phone until the Phase 5 identity decision (D-3, deferred).
/// Reads need customer.read, writes need customer.write. Lifecycle:
/// ACTIVE ⇄ INACTIVE; delete is guarded (a customer with a loyalty account
/// or addresses cannot be deleted — 409). Code is unique per tenant, and a
/// duplicate code returns 409. The customer master is structure only until
/// the Phase 5 freeze — names and the identity key are to confirm, not
/// invented here.
/// </summary>
[Route("api/customers")]
public sealed class CustomersController : ApiControllerBase
{
    private readonly ISender _sender;

    public CustomersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<PagedResult<CustomerResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCustomersQuery(new PaginationParams(page, pageSize), status, search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CustomerResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCustomerByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/addresses")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<PagedResult<CustomerAddressResponse>>> ListAddresses(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? addressType = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCustomerAddressesQuery(new PaginationParams(page, pageSize), id, addressType), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerResponse>> Create(
        [FromBody] CreateCustomerRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCustomerCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerResponse>> Update(Guid id,
        [FromBody] UpdateCustomerRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateCustomerCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateCustomerCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateCustomerCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteCustomerCommand(id), ct);
        return ToActionResult(result);
    }
}
