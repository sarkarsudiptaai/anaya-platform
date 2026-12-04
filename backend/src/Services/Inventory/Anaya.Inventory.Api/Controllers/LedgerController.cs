using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Queries.Ledger;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// The append-only inventory ledger: every physical stock movement in the
/// platform, quantities only, never money. Read-only — inventory.read. Rows
/// are never updated or deleted; a correction is a new reversing movement.
/// </summary>
[Route("api/ledger")]
public sealed class LedgerController : ApiControllerBase
{
    private readonly ISender _sender;

    public LedgerController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<InventoryLedgerResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? documentType = null, [FromQuery] Guid? documentId = null,
        [FromQuery] string? movementType = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListLedgerEntriesQuery(new PaginationParams(page, pageSize), skuId, storeId,
                documentType, documentId, movementType), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<InventoryLedgerResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetLedgerEntryByIdQuery(id), ct);
        return ToActionResult(result);
    }
}
