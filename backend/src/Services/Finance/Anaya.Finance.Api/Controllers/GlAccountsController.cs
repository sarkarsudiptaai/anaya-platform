using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.GlAccounts;
using Anaya.Finance.Application.Queries.GlAccounts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// GL accounts: the chart of accounts (money only, no stock quantities).
/// Reads need finance.read, writes need finance.write. Lifecycle:
/// ACTIVE ⇄ INACTIVE; delete is guarded (an account with postings cannot
/// be deleted — 409). Code is unique per tenant, and a duplicate code
/// returns 409. The account type is set at creation and never changes, and
/// there is no reparenting. D-4 frozen 2026-12-20: simple traditional
/// books, flat heads auto-created by Slice 12 posting templates.
/// </summary>
[Route("api/gl-accounts")]
public sealed class GlAccountsController : ApiControllerBase
{
    private readonly ISender _sender;

    public GlAccountsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<GlAccountResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? accountType = null,
        [FromQuery] Guid? parentId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListGlAccountsQuery(new PaginationParams(page, pageSize), status,
                accountType, parentId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<GlAccountResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetGlAccountByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GlAccountResponse>> Create(
        [FromBody] CreateGlAccountRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateGlAccountCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GlAccountResponse>> Update(Guid id,
        [FromBody] UpdateGlAccountRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateGlAccountCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GlAccountResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateGlAccountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GlAccountResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateGlAccountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteGlAccountCommand(id), ct);
        return ToActionResult(result);
    }
}
