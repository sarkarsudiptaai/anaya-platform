using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Queries.CustomerAddresses;
using Anaya.Customer.Application.Queries.Customers;
using Anaya.Customer.Application.Queries.Slice10;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Customers: the retail (B2C) customer master. Slice 10 Part A — D-3
/// FROZEN by Babi (2026-12-20): PHONE-FIRST identity, normalised mobile
/// unique per tenant; duplicate create/quick-create is a 409 carrying the
/// existing id. Lookup/quick-create/consent are till permissions
/// (customer.read / customer.quick-create / customer.consent.write);
/// merge and privacy export/erase are manager permissions
/// (customer.merge / customer.privacy.manage), maker-checker with reason.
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

    [HttpGet("lookup")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CustomerResponse>> LookupByPhone(
        [FromQuery] string phone, CancellationToken ct)
    {
        var result = await _sender.Send(new LookupCustomerByPhoneQuery(phone), ct);
        return ToActionResult(result);
    }

    [HttpPost("quick-create")]
    [RequirePermission("customer.quick-create")]
    public async Task<ActionResult<CustomerResponse>> QuickCreate(
        [FromBody] QuickCreateCustomerRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new QuickCreateCustomerCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>Slice 10 Part B till picker: phone → identity + points +
    /// udhaar + consent in one call. Unknown number 404.</summary>
    [HttpGet("till-summary")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CustomerTillSummaryResponse>> TillSummaryByPhone(
        [FromQuery] string phone, CancellationToken ct)
    {
        var result = await _sender.Send(
            new CustomerTillSummaryByPhoneQuery(phone), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/till-summary")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CustomerTillSummaryResponse>> TillSummary(
        Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CustomerTillSummaryQuery(id), ct);
        return ToActionResult(result);
    }

    /// <summary>Slice 10 Part B: republish device-pack till snapshots for
    /// every customer (bootstrap/repair for POS packs).</summary>
    [HttpPost("till-sync/republish")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<TillSyncRepublishResponse>> RepublishTillSync(
        CancellationToken ct)
    {
        var result = await _sender.Send(new RepublishTillSyncCommand(), ct);
        return ToActionResult(result);
    }

    [HttpGet("dedupe-report")]
    [RequirePermission("customer.merge")]
    public async Task<ActionResult<DedupeReportResponse>> DedupeReport(
        CancellationToken ct)
    {
        var result = await _sender.Send(new DedupeReportQuery(), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/consent")]
    [RequirePermission("customer.consent.write")]
    public async Task<ActionResult<CustomerResponse>> SetConsent(Guid id,
        [FromBody] ConsentRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure)
        {
            return ToActionResult(actor);
        }

        var result = await _sender.Send(new SetConsentCommand(id, actor.Value, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/merge")]
    [RequirePermission("customer.merge")]
    public async Task<ActionResult<CustomerResponse>> Merge(Guid id,
        [FromBody] MergeCustomerRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure)
        {
            return ToActionResult(actor);
        }

        var result = await _sender.Send(new MergeCustomerCommand(id, actor.Value, request), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/export")]
    [RequirePermission("customer.privacy.manage")]
    public async Task<ActionResult<CustomerExportResponse>> Export(Guid id,
        CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure)
        {
            return ToActionResult(actor);
        }

        var result = await _sender.Send(new ExportCustomerQuery(id, actor.Value), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/erase")]
    [RequirePermission("customer.privacy.manage")]
    public async Task<ActionResult<CustomerResponse>> Erase(Guid id,
        [FromBody] EraseCustomerRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure)
        {
            return ToActionResult(actor);
        }

        var result = await _sender.Send(new EraseCustomerCommand(id, actor.Value, request), ct);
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
