using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Handheld;
using Anaya.Inventory.Application.Commands.Stock;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Physical stock movements that change the balance buckets: transfers
/// between stores, quarantine holds and their release/disposal. Writes need
/// inventory.write. Every call writes a ledger row in the same transaction —
/// the balance is the ledger's projection, never edited in place.
/// </summary>
[Route("api/stock")]
public sealed class StockController : ApiControllerBase
{
    private readonly ISender _sender;

    public StockController(ISender sender)
    {
        _sender = sender;
    }

    /// <summary>
    /// Direct manual transfer between stores (adjustment use only). A
    /// Warehouse stock-transfer document moves its quantities through the
    /// dispatch/receipt events (integration pass §8 L12/L13) — do not call
    /// this for one, it would double-post.
    /// </summary>
    [HttpPost("transfer")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<TransferStockResponse>> Transfer(
        [FromBody] TransferStockRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new TransferStockCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpPost("quarantine")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockBalanceResponse>> Quarantine(
        [FromBody] QuarantineStockRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new QuarantineStockCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpPost("release-quarantine")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockBalanceResponse>> ReleaseQuarantine(
        [FromBody] ReleaseQuarantineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new ReleaseQuarantineCommand(request), ct);
        return ToActionResult(result);
    }

    [HttpPost("dispose-quarantined")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockBalanceResponse>> DisposeQuarantined(
        [FromBody] DisposeQuarantinedStockRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new DisposeQuarantinedStockCommand(request), ct);
        return ToActionResult(result);
    }

    /// <summary>Scan-to-register deduction (S-E6.9): registering a scanned
    /// product deducts it from the store atomically against governed
    /// availability; idempotent by key; oversell is a 409, never negative.</summary>
    [HttpPost("scan-deduct")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<ScanDeductResponse>> ScanDeduct(
        [FromBody] ScanDeductRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(new ScanDeductCommand(request), ct));
}
