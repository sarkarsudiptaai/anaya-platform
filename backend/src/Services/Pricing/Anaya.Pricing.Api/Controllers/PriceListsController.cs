using Anaya.Pricing.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pricing.Api;

public sealed record CreatePriceListRequest(string Code, string Name, string Scope, Guid? StoreId,
    string? Currency, DateOnly? EffectiveFrom, DateOnly? EffectiveTo);

public sealed class PriceListsController(ISender sender) : ApiControllerBase
{
    [HttpGet]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPriceListsQuery(new PaginationParams(page, pageSize)), ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> GetById(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new GetPriceListQuery(id), ct));

    [HttpPost]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Create([FromBody] CreatePriceListRequest request, CancellationToken ct = default)
    {
        var result = await sender.Send(new CreatePriceListCommand(request.Code, request.Name,
            request.Scope, request.StoreId, request.Currency, request.EffectiveFrom, request.EffectiveTo), ct);
        if (result.IsFailure) return ToActionResult(result);
        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Activate(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ActivatePriceListCommand(id), ct));

    [HttpPost("{id:guid}/archive")]
    [RequirePermission(PricingPermissions.Write)]
    public async Task<ActionResult> Archive(Guid id, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ArchivePriceListCommand(id), ct));

    [HttpGet("{id:guid}/items")]
    [RequirePermission(PricingPermissions.Read)]
    public async Task<ActionResult> ListItems(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPriceListItemsQuery(id, new PaginationParams(page, pageSize)), ct));
}
