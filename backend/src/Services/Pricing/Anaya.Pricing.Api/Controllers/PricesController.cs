using Anaya.Pricing.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

public sealed record SetPriceRequest(Guid PriceListId, Guid SkuId, decimal? Mrp,
    decimal SellingPrice, DateOnly ValidFrom, DateOnly? ValidTo, string? Reason);

public sealed class PricesController(ISender sender) : ApiControllerBase
{
    /// <summary>The single price a till or an order should charge right now.</summary>
    [HttpGet("effective")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> GetEffective([FromQuery] Guid skuId, [FromQuery] Guid? storeId,
        [FromQuery] DateOnly? asOf, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new GetEffectivePriceQuery(skuId, storeId, asOf), ct));

    /// <summary>Direct price set — use the approval flow for margin-sensitive changes.</summary>
    [HttpPost("set")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> SetPrice([FromBody] SetPriceRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new SetPriceCommand(request.PriceListId, request.SkuId,
            request.Mrp, request.SellingPrice, request.ValidFrom, request.ValidTo, request.Reason, CurrentUserId), ct));

    [HttpGet("history")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> History([FromQuery] Guid skuId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPriceHistoryQuery(skuId, new PaginationParams(page, pageSize)), ct));
}
