using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.LoyaltyTiers;
using Anaya.Customer.Application.Queries.LoyaltyTiers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Loyalty tiers: points thresholds and earn multipliers per tier. Reads need
/// customer.read, writes need customer.write. Tier names, minimum points and
/// multipliers are to confirm at the Phase 5 freeze — the values here are
/// whatever the operator configures, not invented defaults. A tier in use by
/// an account cannot be deleted — 409.
/// </summary>
[Route("api/loyalty-tiers")]
public sealed class LoyaltyTiersController : ApiControllerBase
{
    private readonly ISender _sender;

    public LoyaltyTiersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<PagedResult<LoyaltyTierResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListLoyaltyTiersQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<LoyaltyTierResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetLoyaltyTierByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyTierResponse>> Create(
        [FromBody] CreateLoyaltyTierRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateLoyaltyTierCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyTierResponse>> Update(Guid id,
        [FromBody] UpdateLoyaltyTierRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateLoyaltyTierCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteLoyaltyTierCommand(id), ct);
        return ToActionResult(result);
    }
}
