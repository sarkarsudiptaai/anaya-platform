using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.CustomerAddresses;
using Anaya.Customer.Application.Queries.CustomerAddresses;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Customer addresses: one or more addresses per customer, one marked as the
/// default. Reads need customer.read, writes need customer.write. The owning
/// customer id travels in the create body (the command takes the request as a
/// whole); the list lives on the customer route
/// (GET /api/customers/{id}/addresses). Setting a new default clears the
/// previous default on the same customer in the same transaction.
/// </summary>
[Route("api/customer-addresses")]
public sealed class CustomerAddressesController : ApiControllerBase
{
    private readonly ISender _sender;

    public CustomerAddressesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CustomerAddressResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCustomerAddressByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerAddressResponse>> Create(
        [FromBody] CreateCustomerAddressRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCustomerAddressCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerAddressResponse>> Update(Guid id,
        [FromBody] UpdateCustomerAddressRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateCustomerAddressCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteCustomerAddressCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/set-default")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<CustomerAddressResponse>> SetDefault(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SetDefaultCustomerAddressCommand(id), ct);
        return ToActionResult(result);
    }
}
