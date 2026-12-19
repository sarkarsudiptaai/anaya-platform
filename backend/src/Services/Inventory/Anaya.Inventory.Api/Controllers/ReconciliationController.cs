using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Queries.Reconciliation;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// On-demand leg reconciliation (S-E1.9): does the balance projection
/// still agree with the append-only ledger and the hold documents?
/// Read-only — inventory.read. An empty breaks list is a clean
/// reconciliation; each break row carries both sides of the failed check.
/// Scope is Inventory-owned truth only (stock↔ledger, reserved↔active
/// reservations, allocated↔approved allocations, negative available):
/// returns↔quarantine and sales↔stock belong to Returns/POS and join at
/// scheduled reconciliation (S-E12.6), as does automatic Exceptions-case
/// raising — breaks are reported here, not cased, until that pattern
/// exists. Optional storeId/skuId narrow the check.
/// </summary>
[Route("api/reconciliation")]
public sealed class ReconciliationController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReconciliationController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet("stock")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<StockReconciliationResponse>> ReconcileStock(
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? skuId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(new ReconcileStockQuery(storeId, skuId), ct);
        return ToActionResult(result);
    }
}
