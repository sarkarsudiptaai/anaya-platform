using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Queries.LoyaltyAccounts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Loyalty accounts: one account per customer, holding the points balance.
/// Reads need customer.read, writes need customer.write. Points are earned,
/// redeemed or adjusted through this API by the till/POS — there is no
/// consumer that earns points from a sale event (the earn rule is not in the
/// DDL, so no consumer is invented). Every points change is a balance
/// mutation plus an append-only transaction row in the same unit of work,
/// and the tier is recomputed from the thresholds after every change.
/// Expiry is an ADJUST with a negative delta (the DDL carries no EXPIRE
/// transaction type). Redeeming more points than the balance holds is a 400.
/// </summary>
[Route("api/loyalty-accounts")]
public sealed class LoyaltyAccountsController : ApiControllerBase
{
    private readonly ISender _sender;

    public LoyaltyAccountsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetLoyaltyAccountByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("by-customer/{customerId:guid}")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<LoyaltyAccountResponse>> GetByCustomer(Guid customerId,
        CancellationToken ct)
    {
        var result = await _sender.Send(new GetLoyaltyAccountByCustomerQuery(customerId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/transactions")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<PagedResult<LoyaltyTransactionResponse>>> ListTransactions(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? txnType = null, [FromQuery] Guid? saleId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListLoyaltyTransactionsQuery(new PaginationParams(page, pageSize), id, txnType, saleId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{customerId:guid}/enroll")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Enroll(Guid customerId,
        CancellationToken ct)
    {
        var result = await _sender.Send(new EnrollLoyaltyAccountCommand(customerId), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/earn")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Earn(Guid id,
        [FromBody] EarnPointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new EarnPointsCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/redeem")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Redeem(Guid id,
        [FromBody] RedeemPointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RedeemPointsCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/adjust")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Adjust(Guid id,
        [FromBody] AdjustPointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AdjustPointsCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/expire")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Expire(Guid id,
        [FromBody] ExpirePointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ExpirePointsCommand(id, request), ct);
        return ToActionResult(result);
    }
}
