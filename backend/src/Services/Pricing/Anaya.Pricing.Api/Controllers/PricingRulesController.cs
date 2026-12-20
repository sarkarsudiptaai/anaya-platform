using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

/// <summary>Slice 11 pricing rules engine (S-E9.7): rules + basket quote.
/// Quote/simulate is read-only and returns the explain trace.</summary>
[Route("api/pricing-rules")]
public sealed class PricingRulesController(ISender sender) : ApiControllerBase
{
    public sealed record CreateRuleRequest(string Code, string Name, string RuleType, int Priority = 100,
        bool Stackable = false, string? ExclusivityGroup = null, Guid? SkuId = null, Guid? CategoryId = null,
        decimal? MinQty = null, decimal? ThresholdAmount = null, decimal Value = 0,
        decimal? MaxDiscountAmount = null, decimal? BuyQty = null, decimal? GetQty = null,
        IReadOnlyList<Guid>? BundleSkuIds = null, string? CouponCode = null,
        DateTimeOffset? ValidFrom = null, DateTimeOffset? ValidTo = null, bool Activate = true);
    public sealed record QuoteRequest(IReadOnlyList<QuoteLineInput> Lines,
        IReadOnlyList<string>? CouponCodes = null, DateTimeOffset? AsOf = null);

    [HttpGet, RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult<PagedResult<PricingRuleResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPricingRulesQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost, RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult<PricingRuleResponse>> Create([FromBody] CreateRuleRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreatePricingRuleCommand(r.Code, r.Name, r.RuleType, r.Priority,
            r.Stackable, r.ExclusivityGroup, r.SkuId, r.CategoryId, r.MinQty, r.ThresholdAmount, r.Value,
            r.MaxDiscountAmount, r.BuyQty, r.GetQty, r.BundleSkuIds, r.CouponCode, r.ValidFrom, r.ValidTo,
            r.Activate), ct));

    [HttpPost("{id:guid}/activate"), RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult<PricingRuleResponse>> Activate(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new ActivatePricingRuleCommand(id), ct));

    [HttpPost("{id:guid}/archive"), RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult<PricingRuleResponse>> Archive(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new ArchivePricingRuleCommand(id), ct));

    [HttpPost("quote"), RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult<PriceQuote>> Quote([FromBody] QuoteRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new QuoteBasketCommand(r.Lines, r.CouponCodes, r.AsOf), ct));

    /// <summary>Simulation is the same read-only quote (golden-case friendly).</summary>
    [HttpPost("simulate"), RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult<PriceQuote>> Simulate([FromBody] QuoteRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new QuoteBasketCommand(r.Lines, r.CouponCodes, r.AsOf), ct));
}
