using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Adjustments;
using Anaya.Inventory.Application.Queries.Adjustments;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Manual stock corrections. Reads need inventory.read, writes need
/// inventory.write. Lifecycle: DRAFT → PENDING_APPROVAL → APPROVED → POSTED,
/// REJECTED from PENDING_APPROVAL. Posting writes a signed correction to the
/// ledger; adjustments never edit past ledger rows. The approver id comes
/// from the JWT, never from the request body.
/// </summary>
[Route("api/adjustments")]
public sealed class AdjustmentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AdjustmentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<StockAdjustmentResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAdjustmentsQuery(new PaginationParams(page, pageSize), skuId, storeId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<StockAdjustmentResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAdjustmentByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAdjustmentResponse>> Create(
        [FromBody] CreateAdjustmentRequest request, CancellationToken ct)
    {
        var creator = CurrentUserId();
        var result = await _sender.Send(new CreateAdjustmentCommand(request,
            creator.IsSuccess ? creator.Value : null), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/submit-for-approval")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAdjustmentResponse>> SubmitForApproval(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SubmitAdjustmentForApprovalCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAdjustmentResponse>> Approve(Guid id, CancellationToken ct)
    {
        var approver = CurrentUserId();
        if (approver.IsFailure)
        {
            return ToActionResult(approver);
        }

        var highTier = User.Claims.Any(c => c.Type == "perm"
            && c.Value == "inventory.adjust.approve.high");
        var result = await _sender.Send(
            new ApproveAdjustmentCommand(id, approver.Value, highTier), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAdjustmentResponse>> Reject(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new RejectAdjustmentCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/post")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<StockAdjustmentResponse>> Post(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new PostAdjustmentCommand(id), ct);
        return ToActionResult(result);
    }
}
