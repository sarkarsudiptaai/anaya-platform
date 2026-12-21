using Anaya.Orders.Application;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Storefront own-orders reads (C6/G5) + COD checkout (C7). Anonymous w.r.t. staff auth at
/// service and Gateway (narrow /orders/api/storefront/** route); every
/// route is gated by <see cref="RequireCustomerAttribute"/> (customer JWT
/// only — staff tokens rejected) and pinned to that customer + tenant.
/// </summary>
[AllowAnonymous]
[RequireCustomer]
[Route("api/storefront")]
public sealed class StorefrontController(ISender sender) : ApiControllerBase
{
    [HttpGet("me/orders")]
    public async Task<ActionResult> Orders(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 24,
        CancellationToken ct = default) =>
        ToActionResult(await sender.Send(
            new ListStorefrontOrdersQuery(CustomerId, page, pageSize), ct));

    [HttpGet("me/orders/{id:guid}")]
    public async Task<ActionResult> Order(Guid id, CancellationToken ct) =>
        ToActionResult(await sender.Send(new GetStorefrontOrderQuery(CustomerId, id), ct));

    [HttpGet("me/orders/{id:guid}/tracking")]
    public async Task<ActionResult> Tracking(Guid id, CancellationToken ct) =>
        ToActionResult(await sender.Send(
            new GetStorefrontOrderTrackingQuery(CustomerId, id), ct));

    // ------------------------------------------------------------ C7
    // COD checkout. Server price/tax/ATP authority; the body carries no
    // totals. Errors answer {code, message, lineErrors} with honest
    // 409 (stock/slot) / 422 (validation, unserviceable, loyalty
    // deferred) / 503 (authority unreachable) — no partial order.

    [HttpPost("checkout")]
    public async Task<ActionResult> Checkout(
        [FromBody] StorefrontCheckoutRequest request, CancellationToken ct)
    {
        var outcome = await sender.Send(new PlaceStorefrontCheckoutCommand(
            CustomerId, TenantId, BearerToken, request), ct);
        if (!outcome.IsSuccess)
        {
            return CheckoutError(outcome.Error!);
        }

        // 201 fresh placement; 200 idempotent replay of the original.
        return outcome.Value!.IdempotentReplay
            ? Ok(outcome.Value)
            : StatusCode(StatusCodes.Status201Created, outcome.Value);
    }

    [HttpPost("checkout/quote")]
    public async Task<ActionResult> Quote(
        [FromBody] StorefrontCheckoutRequest request, CancellationToken ct) =>
        CheckoutResult(await sender.Send(new QuoteStorefrontCheckoutCommand(
            CustomerId, TenantId, BearerToken, request), ct));

    [HttpPost("orders/{id:guid}/cancel")]
    public async Task<ActionResult> Cancel(Guid id, CancellationToken ct) =>
        CheckoutResult(await sender.Send(
            new CancelStorefrontOrderCommand(CustomerId, TenantId, id), ct));

    [HttpPost("orders/{id:guid}/reorder")]
    public async Task<ActionResult> Reorder(Guid id, CancellationToken ct) =>
        CheckoutResult(await sender.Send(
            new ReorderStorefrontOrderCommand(CustomerId, TenantId, id), ct));

    private ActionResult CheckoutResult<T>(StorefrontOutcome<T> outcome) =>
        StorefrontCheckoutHttp.Result(this, outcome);

    private ActionResult CheckoutError(StorefrontCheckoutError error) =>
        StorefrontCheckoutHttp.Error(this, error);

    private Guid TenantId =>
        ((StorefrontCustomerPrincipal)HttpContext.Items[StorefrontCustomerToken.ItemsKey]!)
        .TenantId;

    private string? BearerToken
    {
        get
        {
            var header = Request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? header["Bearer ".Length..].Trim()
                : null;
        }
    }

    private Guid CustomerId =>
        ((StorefrontCustomerPrincipal)HttpContext.Items[StorefrontCustomerToken.ItemsKey]!)
        .CustomerId;
}

/// <summary>
/// Public delivery-slots read (C7): serviceability, charge rule and slot
/// capacity for a pincode/date — needed before login for the pincode
/// check, same public pattern as the C6 catalog/price/ATP reads.
/// Tenant/store are explicit GUID query parameters, validated, tenant
/// override pinned explicitly. Checkout itself stays customer-JWT only.
/// </summary>
[AllowAnonymous]
[Route("api/storefront")]
public sealed class StorefrontDeliverySlotsController(
    ISender sender, Anaya.Shared.Kernel.IOverrideableTenantProvider tenant)
    : ApiControllerBase
{
    [HttpGet("delivery-slots")]
    public async Task<ActionResult> DeliverySlots(
        [FromQuery] Guid tenantId, [FromQuery] Guid storeId,
        [FromQuery] string? pincode, [FromQuery] DateOnly? date,
        CancellationToken ct)
    {
        if (tenantId == Guid.Empty)
        {
            return Problem(detail: "tenantId is required.", statusCode: 400);
        }

        tenant.OverrideTenantId = tenantId;
        return StorefrontCheckoutHttp.Result(this,
            await sender.Send(new GetStorefrontDeliverySlotsQuery(
                tenantId, tenantId, storeId, pincode, date), ct));
    }
}

internal static class StorefrontCheckoutHttp
{
    public static ActionResult Result<T>(
        ControllerBase controller, StorefrontOutcome<T> outcome) =>
        outcome.IsSuccess
            ? controller.Ok(outcome.Value)
            : Error(controller, outcome.Error!);

    public static ActionResult Error(
        ControllerBase controller, StorefrontCheckoutError error) =>
        controller.StatusCode(error.Status, new
        {
            code = error.Code,
            message = error.Message,
            lineErrors = error.LineErrors.Select(e => new
            {
                skuId = e.SkuId,
                code = e.Code,
                message = e.Message,
                availableQty = e.AvailableQty,
            }),
        });
}
