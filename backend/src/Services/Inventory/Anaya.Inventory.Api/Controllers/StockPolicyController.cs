using Anaya.Inventory.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>Slice 11 stock policies (S-E9.11).</summary>
[Route("api/stock-policies")]
public sealed class StockPolicyController(ISender sender) : ApiControllerBase
{
    public sealed record UpsertRequest(Guid? SkuId, bool BatchTracked, bool SerialTracked,
        string? PickPolicy, int ExpiryAlertDays = 30, bool ExpiryBlockSale = true, bool RecallTraceEnabled = true);

    [HttpGet, RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<StockPolicyDto>>> List(CancellationToken ct)
        => ToActionResult(await sender.Send(new ListStockPoliciesQuery(), ct));

    [HttpGet("effective"), RequirePermission("inventory.read")]
    public async Task<ActionResult<StockPolicyDto>> Effective([FromQuery] Guid? skuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new GetStockPolicyQuery(skuId), ct));

    [HttpPut, RequirePermission("inventory.write")]
    public async Task<ActionResult<StockPolicyDto>> Upsert([FromBody] UpsertRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertStockPolicyCommand(r.SkuId, r.BatchTracked,
            r.SerialTracked, r.PickPolicy, r.ExpiryAlertDays, r.ExpiryBlockSale, r.RecallTraceEnabled), ct));

    [HttpGet("pick-order"), RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<PickCandidateDto>>> PickOrder(
        [FromQuery] Guid skuId, [FromQuery] Guid? storeId, CancellationToken ct)
        => ToActionResult(await sender.Send(new PickOrderQuery(skuId, storeId), ct));

    [HttpGet("near-expiry"), RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<PickCandidateDto>>> NearExpiry([FromQuery] Guid? skuId, CancellationToken ct)
        => ToActionResult(await sender.Send(new NearExpiryQuery(skuId), ct));

    [HttpGet("validate-sale"), RequirePermission("inventory.read")]
    public async Task<ActionResult<bool>> ValidateSale([FromQuery] Guid skuId,
        [FromQuery] string? serialNumber, [FromQuery] Guid? batchId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ValidateStockSaleQuery(skuId, serialNumber, batchId), ct));
}
