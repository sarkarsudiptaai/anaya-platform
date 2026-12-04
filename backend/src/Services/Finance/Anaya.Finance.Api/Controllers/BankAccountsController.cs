using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.BankAccounts;
using Anaya.Finance.Application.Queries.BankAccounts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Bank accounts: bank accounts used for settlement and reconciliation.
/// Reads need finance.read, writes need finance.write. Lifecycle:
/// ACTIVE ⇄ INACTIVE; delete is guarded. Only the masked account number is
/// stored — bank names, account numbers and IFSC values come from the
/// master-data freeze; nothing is seeded here.
/// </summary>
[Route("api/bank-accounts")]
public sealed class BankAccountsController : ApiControllerBase
{
    private readonly ISender _sender;

    public BankAccountsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<BankAccountResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListBankAccountsQuery(new PaginationParams(page, pageSize), status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<BankAccountResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetBankAccountByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BankAccountResponse>> Create(
        [FromBody] CreateBankAccountRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateBankAccountCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BankAccountResponse>> Update(Guid id,
        [FromBody] UpdateBankAccountRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateBankAccountCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BankAccountResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateBankAccountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BankAccountResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateBankAccountCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteBankAccountCommand(id), ct);
        return ToActionResult(result);
    }
}
