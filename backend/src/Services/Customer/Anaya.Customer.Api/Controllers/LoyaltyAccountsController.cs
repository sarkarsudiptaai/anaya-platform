using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Queries.LoyaltyAccounts;
using Anaya.Customer.Application.Queries.Slice10;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

/// <summary>
/// Loyalty accounts: one account per customer, holding the points balance.
/// Slice 10 Part A: sale-driven earn/clawback runs through consumers
/// (PosSaleCompleted/Voided, ReturnRefunded); this API carries manual
/// earn (customer.write), till redeem (customer.loyalty.redeem), manager
/// adjust/expire (customer.loyalty.adjust), the liability feed and the
/// expiry sweep trigger. Every mutation is idempotency-key aware.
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

    [HttpGet("liability")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<LoyaltyLiabilityResponse>> Liability(
        CancellationToken ct)
    {
        var result = await _sender.Send(new LoyaltyLiabilityQuery(), ct);
        return ToActionResult(result);
    }

    [HttpPost("liability/report")]
    [RequirePermission("customer.write")]
    public async Task<ActionResult<LoyaltyLiabilityResponse>> ReportLiability(
        CancellationToken ct)
    {
        var result = await _sender.Send(new ReportLoyaltyLiabilityCommand(), ct);
        return ToActionResult(result);
    }

    [HttpPost("expire-due")]
    [RequirePermission("customer.loyalty.adjust")]
    public async Task<ActionResult<ExpireDuePointsResponse>> ExpireDue(
        CancellationToken ct)
    {
        var result = await _sender.Send(new ExpireDuePointsCommand(), ct);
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
    [RequirePermission("customer.loyalty.redeem")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Redeem(Guid id,
        [FromBody] RedeemPointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RedeemPointsCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/adjust")]
    [RequirePermission("customer.loyalty.adjust")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Adjust(Guid id,
        [FromBody] AdjustPointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AdjustPointsCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/expire")]
    [RequirePermission("customer.loyalty.adjust")]
    public async Task<ActionResult<LoyaltyAccountResponse>> Expire(Guid id,
        [FromBody] ExpirePointsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ExpirePointsCommand(id, request), ct);
        return ToActionResult(result);
    }
}
