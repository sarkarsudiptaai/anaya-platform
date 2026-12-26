using Anaya.Customer.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Customer.Api.Controllers;

public sealed record OtpRequestBody(Guid TenantId, string? Phone);
public sealed record OtpVerifyBody(Guid TenantId, string? Phone, string? Code);
public sealed record RefreshBody(string? RefreshToken);

/// <summary>
/// Storefront customer auth + own-data surface (C6/G3-G5). Anonymous w.r.t.
/// staff auth at service and Gateway (narrow /customer/api/storefront/**
/// route); /me routes are gated by <see cref="RequireCustomerAttribute"/>
/// (customer JWT only — staff tokens rejected). Dev OTP codes are returned
/// only in Development with StorefrontOtp:AllowDevCode=true explicitly.
/// </summary>
[AllowAnonymous]
[Route("api/storefront")]
public sealed class StorefrontController(
    ISender sender, IWebHostEnvironment environment, StorefrontOptions options)
    : ApiControllerBase
{
    [HttpPost("auth/otp/request")]
    public async Task<ActionResult> RequestOtp([FromBody] OtpRequestBody body, CancellationToken ct)
    {
        var devAllowed = environment.IsDevelopment() && options.AllowDevCode;
        var result = await sender.Send(new RequestStorefrontOtpCommand(
            body.TenantId, body.Phone ?? string.Empty, devAllowed), ct);
        return ToStorefrontResult(result);
    }

    [HttpPost("auth/otp/verify")]
    public async Task<ActionResult> VerifyOtp([FromBody] OtpVerifyBody body, CancellationToken ct)
    {
        var result = await sender.Send(new VerifyStorefrontOtpCommand(
            body.TenantId, body.Phone ?? string.Empty, body.Code ?? string.Empty), ct);
        return ToStorefrontResult(result);
    }

    [HttpPost("auth/refresh")]
    public async Task<ActionResult> Refresh([FromBody] RefreshBody body, CancellationToken ct)
    {
        var result = await sender.Send(
            new RefreshStorefrontSessionCommand(body.RefreshToken ?? string.Empty), ct);
        return ToStorefrontResult(result);
    }

    [HttpPost("auth/logout")]
    public async Task<ActionResult> Logout([FromBody] RefreshBody body, CancellationToken ct)
    {
        await sender.Send(
            new LogoutStorefrontSessionCommand(body.RefreshToken ?? string.Empty), ct);
        return NoContent();
    }

    [HttpGet("me")]
    [RequireCustomer]
    public async Task<ActionResult> Me(CancellationToken ct) =>
        ToActionResult(await sender.Send(new GetStorefrontMeQuery(CustomerId), ct));

    [HttpGet("me/loyalty")]
    [RequireCustomer]
    public async Task<ActionResult> Loyalty(CancellationToken ct) =>
        ToActionResult(await sender.Send(new GetStorefrontLoyaltyQuery(CustomerId), ct));

    [HttpPost("me/loyalty/quote")]
    [RequireCustomer]
    public async Task<ActionResult> LoyaltyQuote(
        [FromBody] StorefrontLoyaltyQuoteRequest request, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new QuoteStorefrontLoyaltyCommand(CustomerId, request.Points), ct));

    [HttpPost("me/loyalty/redeem")]
    [RequireCustomer]
    public async Task<ActionResult> LoyaltyRedeem(
        [FromBody] StorefrontLoyaltyRedeemRequest request, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new RedeemStorefrontLoyaltyCommand(CustomerId, request), ct));

    [HttpPost("me/loyalty/reverse")]
    [RequireCustomer]
    public async Task<ActionResult> LoyaltyReverse(
        [FromBody] StorefrontLoyaltyRedeemRequest request, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new ReverseStorefrontLoyaltyCommand(CustomerId, request), ct));

    [HttpGet("me/addresses")]
    [RequireCustomer]
    public async Task<ActionResult> Addresses(CancellationToken ct) =>
        ToActionResult(await sender.Send(new ListStorefrontAddressesQuery(CustomerId), ct));

    [HttpPost("me/addresses")]
    [RequireCustomer]
    public async Task<ActionResult> CreateAddress(
        [FromBody] StorefrontAddressRequest request, CancellationToken ct)
    {
        var result = await sender.Send(
            new CreateStorefrontAddressCommand(CustomerId, request), ct);
        return result.IsSuccess
            ? Created($"/api/storefront/me/addresses/{result.Value!.Id}", result.Value)
            : ToActionResult(result);
    }

    [HttpPut("me/addresses/{id:guid}")]
    [RequireCustomer]
    public async Task<ActionResult> UpdateAddress(
        Guid id, [FromBody] StorefrontAddressRequest request, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new UpdateStorefrontAddressCommand(CustomerId, id, request), ct));

    [HttpDelete("me/addresses/{id:guid}")]
    [RequireCustomer]
    public async Task<ActionResult> DeleteAddress(Guid id, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new DeleteStorefrontAddressCommand(CustomerId, id), ct));

    private Guid CustomerId =>
        ((StorefrontCustomerPrincipal)HttpContext.Items[StorefrontCustomerToken.ItemsKey]!)
        .CustomerId;

    /// <summary>Maps storefront error codes the shared base does not know
    /// (429 rate_limited, 503 not_configured with code NOT_CONFIGURED).</summary>
    private ActionResult ToStorefrontResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        var (status, code) = result.Error!.Code switch
        {
            "rate_limited" => (429, "RATE_LIMITED"),
            "not_configured" => (503, "NOT_CONFIGURED"),
            "unauthorized" => (401, "unauthorized"),
            "validation" => (400, "validation"),
            "not_found" => (404, "not_found"),
            _ => (500, "error"),
        };
        return new ObjectResult(new ProblemDetails
        {
            Status = status,
            Title = result.Error.Message,
            Detail = result.Error.Message,
            Extensions = { ["code"] = code },
        })
        { StatusCode = status };
    }
}
