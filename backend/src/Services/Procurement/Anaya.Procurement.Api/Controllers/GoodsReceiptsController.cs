using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.GoodsReceipts;
using Anaya.Procurement.Application.Queries.GoodsReceipts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Goods receipts. Reads need procurement.read, writes need procurement.write.
/// Lifecycle: DRAFT → QC_PENDING → POSTED (accepted quantities flow into the
/// purchase order lines) or REJECTED from DRAFT/QC_PENDING. A posted GRN is
/// corrected with a supplier return, never an edit.
/// </summary>
[Route("api/goods-receipts")]
public sealed class GoodsReceiptsController : ApiControllerBase
{
    private readonly ISender _sender;

    public GoodsReceiptsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PagedResult<GoodsReceiptResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? purchaseOrderId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListGoodsReceiptsQuery(new PaginationParams(page, pageSize), purchaseOrderId, storeId, status, search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<GoodsReceiptResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetGoodsReceiptByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptResponse>> Create([FromBody] CreateGoodsReceiptRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateGoodsReceiptCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        if (result.IsReplay)
        {
            return Ok(result.Value);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptResponse>> Update(Guid id, [FromBody] CreateGoodsReceiptRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateGoodsReceiptCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/submit-for-qc")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptResponse>> SubmitForQc(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SubmitGoodsReceiptForQcCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/post")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptResponse>> Post(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new PostGoodsReceiptCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptResponse>> Reject(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new RejectGoodsReceiptCommand(id), ct);
        return ToActionResult(result);
    }

    /// <summary>Records the QC outcome for one receipt line: pass or fail.</summary>
    public sealed record RecordQcRequest(bool Passed);

    [HttpPost("{id:guid}/lines/{lineId:guid}/qc")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<GoodsReceiptLineResponse>> RecordQc(Guid id, Guid lineId,
        [FromBody] RecordQcRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(
            new RecordGoodsReceiptQcCommand(id, lineId, request.Passed), ct);
        return ToActionResult(result);
    }
}
