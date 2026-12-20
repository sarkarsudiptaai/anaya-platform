using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Depth;
using Anaya.Inventory.Application.Queries.Depth;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;
namespace Anaya.Inventory.Api.Controllers;
/// <summary>Slice 8 inventory depth: batch balances/FEFO/recall trace,
/// in-transit, WAC valuation/COGS, allocation policy.</summary>
[Route("api/stock-depth")]
public sealed class StockDepthController : ApiControllerBase
{
    private readonly ISender _sender;
    public StockDepthController(ISender sender) => _sender = sender;

    [HttpGet("batch-balances")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<BatchBalanceResponse>>> BatchBalances(
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] int? expiringWithinDays = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(
            new ListBatchBalancesQuery(skuId, storeId, expiringWithinDays), ct));

    [HttpGet("fefo")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<FefoPickResponse>> Fefo(
        [FromQuery] Guid skuId, [FromQuery] Guid storeId, [FromQuery] decimal qty,
        CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new GetFefoPickQuery(skuId, storeId, qty), ct));

    [HttpGet("batches/{batchId:guid}/recall-trace")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<RecallTraceResponse>> RecallTrace(Guid batchId, CancellationToken ct)
        => ToActionResult(await _sender.Send(new GetRecallTraceQuery(batchId), ct));

    [HttpGet("in-transit")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<InTransitResponse>>> InTransit(
        [FromQuery] Guid? storeId = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new ListInTransitQuery(storeId), ct));

    [HttpGet("valuation")]
    [RequirePermission("inventory.valuation.read")]
    public async Task<ActionResult<ValuationSnapshotResponse>> Valuation(
        [FromQuery] Guid? storeId = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new GetValuationSnapshotQuery(storeId), ct));

    [HttpGet("cogs")]
    [RequirePermission("inventory.valuation.read")]
    public async Task<ActionResult<IReadOnlyList<CogsSnapshotResponse>>> Cogs(
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new ListCogsSnapshotsQuery(skuId, storeId), ct));

    [HttpGet("allocation-policies")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<IReadOnlyList<AllocationPolicyResponse>>> Policies(CancellationToken ct)
        => ToActionResult(await _sender.Send(new ListAllocationPoliciesQuery(), ct));

    [HttpPost("allocation-policies")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<AllocationPolicyResponse>> CreatePolicy(
        [FromBody] CreateAllocationPolicyRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new CreateAllocationPolicyCommand(request), ct));

    [HttpPost("allocation-evaluate")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<EvaluateAllocationResponse>> Evaluate(
        [FromBody] EvaluateAllocationRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new EvaluateAllocationCommand(request), ct));
}
