using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.Payables;
using Anaya.Finance.Application.Queries.Payables;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Payables: amounts owed to suppliers (supplier / invoice live in
/// Procurement; no FK across services). Reads need finance.read, writes need
/// finance.write. Lifecycle: OPEN → PARTIAL → PAID, with OVERDUE as a
/// computed sweep (mark-overdue moves past-due OPEN/PARTIAL rows to OVERDUE
/// and returns the count). A payable's status is recomputed by the payment
/// handler when a payment lands against it, never typed by the caller.
/// </summary>
[Route("api/payables")]
public sealed class PayablesController : ApiControllerBase
{
    private readonly ISender _sender;

    public PayablesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<PayableResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] Guid? supplierId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPayablesQuery(new PaginationParams(page, pageSize), status, supplierId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PayableResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPayableByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<PayableResponse>> Create(
        [FromBody] CreatePayableRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePayableCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<PayableResponse>> Update(Guid id,
        [FromBody] UpdatePayableRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdatePayableCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("mark-overdue")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<int>> MarkOverdue(CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOverduePayablesCommand(), ct);
        return ToActionResult(result);
    }
}
