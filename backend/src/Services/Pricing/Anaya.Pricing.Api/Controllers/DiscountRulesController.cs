using Anaya.Pricing.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

public sealed record CreateDiscountRuleRequest(string Code, string Name, string DiscountType,
    decimal Value, decimal? MaxDiscountAmount, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed class DiscountRulesController(ISender sender) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListDiscountRulesQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Create([FromBody] CreateDiscountRuleRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new CreateDiscountRuleCommand(request.Code, request.Name,
            request.DiscountType, request.Value, request.MaxDiscountAmount, request.ValidFrom, request.ValidTo), ct));

    [HttpPost("{id:guid}/activate")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Activate(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ActivateDiscountRuleCommand(id), ct));
}
