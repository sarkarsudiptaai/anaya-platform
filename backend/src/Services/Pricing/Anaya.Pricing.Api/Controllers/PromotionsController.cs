using Anaya.Pricing.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

public sealed record CreatePromotionRequest(string Code, string Name, string? PromotionType,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    decimal? PercentOff = null, decimal? ThresholdAmount = null, decimal? AmountOff = null,
    decimal? BuyQty = null, decimal? GetQty = null, Guid? RuleSkuId = null, bool Stackable = false);

public sealed record AddPromotionSkuRequest(Guid SkuId, string DiscountType, decimal Value);

public sealed class PromotionsController(ISender sender) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPromotionsQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Create([FromBody] CreatePromotionRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new CreatePromotionCommand(request.Code, request.Name,
            request.PromotionType, request.StartsAt, request.EndsAt, request.PercentOff,
            request.ThresholdAmount, request.AmountOff, request.BuyQty, request.GetQty,
            request.RuleSkuId, request.Stackable), ct));

    [HttpPost("{id:guid}/activate")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Activate(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ActivatePromotionCommand(id), ct));

    [HttpPost("{id:guid}/end")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> End(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new EndPromotionCommand(id), ct));

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Cancel(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new CancelPromotionCommand(id), ct));

    [HttpGet("{id:guid}/skus")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> ListSkus(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPromotionSkusQuery(id, new PaginationParams(page, pageSize)), ct));

    [HttpPost("{id:guid}/skus")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> AddSku(Guid id, [FromBody] AddPromotionSkuRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new AddPromotionSkuCommand(id, request.SkuId, request.DiscountType, request.Value), ct));
}
