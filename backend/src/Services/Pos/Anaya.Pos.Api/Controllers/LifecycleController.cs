using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Lifecycle;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Slice 6 POS lifecycle: shift sign-on/off, hold/recall, drawer cash
/// movements, no-sale drawer open, X/Z reports, invoice series gaps and
/// offline blocks. Actor from JWT; manager approver token
/// (X-Approver-Authorization) where money moves above thresholds.
/// </summary>
[Route("api/lifecycle")]
public sealed class LifecycleController : ApiControllerBase
{
    private readonly ISender _sender;
    private readonly ApproverTokenValidator _approver;

    public LifecycleController(ISender sender, ApproverTokenValidator approver)
    {
        _sender = sender;
        _approver = approver;
    }

    [HttpPost("shifts")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<ShiftResponse>> OpenShift(
        [FromBody] OpenShiftRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new OpenShiftCommand(request, CurrentActor()), ct));

    [HttpPost("shifts/{id:guid}/close")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<ShiftResponse>> CloseShift(Guid id,
        [FromBody] CloseShiftRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new CloseShiftCommand(id, request, CurrentActor()), ct));

    [HttpGet("held-sales")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<IReadOnlyList<SaleResponse>>> HeldSales(
        [FromQuery] Guid storeId, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ListHeldSalesQuery(storeId, CurrentActor()), ct));

    [HttpPost("cash-movements")]
    [RequirePermission("pos.sell")]
    public async Task<ActionResult<CashMovementResponse>> RecordCashMovement(
        [FromBody] RecordCashMovementRequest request, CancellationToken ct)
    {
        var approver = Approver(_approver);
        if (approver.IsFailure) return ToErrorResult(approver.Error!);
        return ToActionResult(await _sender.Send(
            new RecordCashMovementCommand(request, CurrentActor(),
                approver.Value), ct));
    }

    [HttpPost("no-sale")]
    [RequirePermission("pos.drawer")]
    public async Task<ActionResult<CashMovementResponse>> NoSale(
        [FromBody] NoSaleRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new NoSaleCommand(request, CurrentActor()), ct));

    [HttpGet("day-sessions/{id:guid}/x-report")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<DayReportResponse>> XReport(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new GetDayReportQuery(id, "X", CurrentActor()), ct));

    [HttpGet("day-sessions/{id:guid}/z-report")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<DayReportResponse>> ZReport(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new GetDayReportQuery(id, "Z", CurrentActor()), ct));

    [HttpPost("day-sessions/{id:guid}/z-report/reprint")]
    [RequirePermission("pos.reprint")]
    public async Task<ActionResult<DayReportResponse>> ReprintZ(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ReprintZCommand(id, CurrentActor()), ct));

    [HttpGet("invoice-gaps")]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<InvoiceGapResponse>> InvoiceGaps(
        [FromQuery] Guid storeId, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new InvoiceGapsQuery(storeId, CurrentActor()), ct));

    [HttpPost("invoice-blocks")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<InvoiceBlockResponse>> AllocateBlock(
        [FromBody] AllocateInvoiceBlockRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new AllocateInvoiceBlockCommand(request, CurrentActor()), ct));
}
