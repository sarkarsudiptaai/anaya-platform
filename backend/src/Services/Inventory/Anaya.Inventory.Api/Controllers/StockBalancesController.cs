using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Queries.Balances;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Current stock per product per store, projected from the ledger. Reads need
/// inventory.read. ATP (available to promise) is physical − reserved −
/// allocated − quarantined; in-transit stock is never promised. Balances are
/// never written directly — stock moves through receipts, issues, transfers,
/// adjustments and cycle counts (see StockController).
/// </summary>
[Route("api/stock-balances")]
public sealed class StockBalancesController : ApiControllerBase
{
    private readonly ISender _sender;

    public StockBalancesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<StockBalanceResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? skuId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListStockBalancesQuery(new PaginationParams(page, pageSize), storeId, skuId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{skuId:guid}/{storeId:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<StockBalanceResponse>> Get(Guid skuId, Guid storeId,
        CancellationToken ct)
    {
        var result = await _sender.Send(new GetStockBalanceQuery(skuId, storeId), ct);
        return ToActionResult(result);
    }

    /// <summary>Slice A: synchronous basket ATP pre-check for POS
    /// (advisory — the sale still posts through the event leg; a
    /// shortfall warns before tender, never blocks offline selling).</summary>
    [HttpPost("atp/check")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<AtpCheckResponse>> CheckAtp(
        [FromBody] AtpCheckRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CheckAtpCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpGet("atp")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<AvailableToPromiseResponse>> GetAvailableToPromise(
        [FromQuery] Guid skuId, [FromQuery] Guid storeId, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAvailableToPromiseQuery(skuId, storeId), ct);
        return ToActionResult(result);
    }
}
