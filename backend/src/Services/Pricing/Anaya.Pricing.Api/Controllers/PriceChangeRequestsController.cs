using Anaya.Pricing.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

public sealed record RequestPriceChangeRequest(Guid SkuId, decimal NewPrice, string? Reason, bool? MarginCheckPassed);

public sealed record ApprovePriceChangeRequest(bool? MarginCheckPassed);

public sealed record ApplyPriceChangeRequest(Guid PriceListId);

public sealed class PriceChangeRequestsController(ISender sender) : ApiControllerBase
{
    [HttpPost]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> RequestPriceChange([FromBody] RequestPriceChangeRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new RequestPriceChangeCommand(request.SkuId, request.NewPrice,
            request.Reason, request.MarginCheckPassed, CurrentUserId), ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> GetById(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new GetPriceChangeRequestQuery(id), ct));

    [HttpGet("pending")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> ListPending([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPendingPriceChangesQuery(new PaginationParams(page, pageSize)), ct));

    /// <summary>Approve a price change. Uses pricing.write — there is no separate pricing.approve permission.</summary>
    [HttpPost("{id:guid}/approve")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Approve(Guid id, [FromBody] ApprovePriceChangeRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ApprovePriceChangeCommand(id, request.MarginCheckPassed, CurrentUserId), ct));

    [HttpPost("{id:guid}/reject")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Reject(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new RejectPriceChangeCommand(id), ct));

    [HttpPost("{id:guid}/apply")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Apply(Guid id, [FromBody] ApplyPriceChangeRequest request, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ApplyPriceChangeCommand(id, request.PriceListId, CurrentUserId), ct));
}
