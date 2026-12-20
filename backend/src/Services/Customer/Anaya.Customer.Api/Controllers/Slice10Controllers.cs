using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.Campaigns;
using Anaya.Customer.Application.Commands.Credit;
using Anaya.Customer.Application.Queries.Slice10;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

// Slice 10 Part A controllers: segments/campaigns/coupons (S-E13.4) and
// udhaar credit. Campaign management is customer.campaign.manage; coupon
// validate/redeem at the till is customer.coupon.redeem; udhaar limit is
// customer.credit.manage, debit/repay customer.credit.transact.

[Route("api/customer-segments")]
public sealed class CustomerSegmentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public CustomerSegmentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<PagedResult<SegmentResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSegmentsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<SegmentResponse>> Create(
        [FromBody] CreateSegmentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSegmentCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/members")]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<SegmentMembersResponse>> Members(Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new SegmentMembersQuery(id), ct);
        return ToActionResult(result);
    }
}

[Route("api/campaigns")]
public sealed class CampaignsController : ApiControllerBase
{
    private readonly ISender _sender;

    public CampaignsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<PagedResult<CampaignResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListCampaignsQuery(
            new PaginationParams(page, pageSize), status), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<CampaignResponse>> Create(
        [FromBody] CreateCampaignRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCampaignCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<CampaignResponse>> Activate(Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateCampaignCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/end")]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<CampaignResponse>> End(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new EndCampaignCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/issue-coupons")]
    [RequirePermission("customer.campaign.manage")]
    public async Task<ActionResult<IssueCouponsResponse>> IssueCoupons(Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new IssueCouponsCommand(id), ct);
        return ToActionResult(result);
    }
}

[Route("api/coupons")]
public sealed class CouponsController : ApiControllerBase
{
    private readonly ISender _sender;

    public CouponsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<PagedResult<CouponResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? customerId = null,
        [FromQuery] Guid? campaignId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListCouponsQuery(
            new PaginationParams(page, pageSize), customerId, campaignId,
            status), ct);
        return ToActionResult(result);
    }

    [HttpPost("validate")]
    [RequirePermission("customer.coupon.redeem")]
    public async Task<ActionResult<CouponValidationResponse>> Validate(
        [FromBody] CouponUseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ValidateCouponQuery(request), ct);
        return ToActionResult(result);
    }

    [HttpPost("redeem")]
    [RequirePermission("customer.coupon.redeem")]
    public async Task<ActionResult<CouponValidationResponse>> Redeem(
        [FromBody] CouponUseRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RedeemCouponCommand(request), ct);
        return ToActionResult(result);
    }
}

[Route("api/customers/{customerId:guid}/credit")]
public sealed class CustomerCreditController : ApiControllerBase
{
    private readonly ISender _sender;

    public CustomerCreditController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CreditAccountResponse>> Get(Guid customerId,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreditAccountQuery(customerId), ct);
        return ToActionResult(result);
    }

    [HttpGet("ageing")]
    [RequirePermission("customer.read")]
    public async Task<ActionResult<CreditAgeingResponse>> Ageing(Guid customerId,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreditAgeingQuery(customerId), ct);
        return ToActionResult(result);
    }

    [HttpPut("limit")]
    [RequirePermission("customer.credit.manage")]
    public async Task<ActionResult<CreditAccountResponse>> SetLimit(Guid customerId,
        [FromBody] SetCreditLimitRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure)
        {
            return ToActionResult(actor);
        }

        var result = await _sender.Send(
            new SetCreditLimitCommand(customerId, actor.Value, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("debit")]
    [RequirePermission("customer.credit.transact")]
    public async Task<ActionResult<CreditAccountResponse>> Debit(Guid customerId,
        [FromBody] CreditDebitRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreditDebitCommand(customerId, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("repay")]
    [RequirePermission("customer.credit.transact")]
    public async Task<ActionResult<CreditAccountResponse>> Repay(Guid customerId,
        [FromBody] CreditRepayRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreditRepayCommand(customerId, request), ct);
        return ToActionResult(result);
    }
}
