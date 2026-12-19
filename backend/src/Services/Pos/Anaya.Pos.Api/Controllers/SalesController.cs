using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Queries.Sales;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Sales: one POS invoice. Reads need pos.read; selling needs pos.sell;
/// voiding needs pos.void plus a manager approver token (Slice 3).
/// Lifecycle: DRAFT → COMPLETED, VOIDED (a void is recorded, never deleted),
/// RETURNED. The charged price stands even if the master price changes later.
/// Completing a sale emits PosSaleCompleted with its lines, so Inventory can
/// post the stock out and consume the reservation without a follow-up read;
/// voiding emits PosSaleVoided. A DRAFT sale emits nothing. A repeated
/// idempotency key returns the original sale instead of charging twice.
/// </summary>
[Route("api/sales")]
public sealed class SalesController : ApiControllerBase
{
    private readonly ISender _sender;
    private readonly ApproverTokenValidator _approver;

    public SalesController(ISender sender, ApproverTokenValidator approver)
    {
        _sender = sender;
        _approver = approver;
    }

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<SaleResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? tillId = null,
        [FromQuery] Guid? daySessionId = null, [FromQuery] Guid? customerId = null,
        [FromQuery] string? status = null, [FromQuery] bool? offlineCreated = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSalesQuery(new PaginationParams(page, pageSize), storeId, tillId,
                daySessionId, customerId, status, offlineCreated), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<SaleResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSaleByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/lines")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<SaleLineResponse>>> ListLines(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSaleLinesQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/payments")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<SalePaymentResponse>>> ListPayments(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSalePaymentsQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<SaleResponse>> Create(
        [FromBody] CreateSaleRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSaleCommand(request, CurrentActor()), ct);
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

    [HttpPost("{id:guid}/lines")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<SaleLineResponse>> AddLine(Guid id,
        [FromBody] AddSaleLineRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddSaleLineCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveSaleLineCommand(id, lineId), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/payments")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<SalePaymentResponse>> AddPayment(Guid id,
        [FromBody] AddSalePaymentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddSalePaymentCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<SaleResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteSaleCommand(id, CurrentActor()), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/void")]
    [RequirePermission("pos.void")]
    public async Task<ActionResult<VoidResponse>> Void(Guid id,
        [FromBody] VoidSaleRequest request, CancellationToken ct)
    {
        var approver = Approver(_approver);
        if (approver.IsFailure)
        {
            return ToErrorResult(approver.Error!);
        }

        var result = await _sender.Send(
            new VoidSaleCommand(id, request, CurrentActor(), approver.Value), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-synced")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<SaleResponse>> MarkSynced(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkSaleSyncedCommand(id), ct);
        return ToActionResult(result);
    }
}
