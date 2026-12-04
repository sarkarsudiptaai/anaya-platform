using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.Receivables;
using Anaya.Finance.Application.Queries.Receivables;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Receivables: amounts owed by B2B customers (customer / order live in
/// Orders; no FK across services). Reads need finance.read, writes need
/// finance.write. Lifecycle: OPEN → PARTIAL → PAID, with OVERDUE as a
/// computed sweep (mark-overdue moves past-due OPEN/PARTIAL rows to OVERDUE
/// and returns the count). A receivable's status is recomputed by the payment
/// handler when a payment lands against it, never typed by the caller.
/// </summary>
[Route("api/receivables")]
public sealed class ReceivablesController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReceivablesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<ReceivableResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] Guid? b2bCustomerId = null,
        [FromQuery] Guid? orderId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReceivablesQuery(new PaginationParams(page, pageSize), status,
                b2bCustomerId, orderId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<ReceivableResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReceivableByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<ReceivableResponse>> Create(
        [FromBody] CreateReceivableRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReceivableCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<ReceivableResponse>> Update(Guid id,
        [FromBody] UpdateReceivableRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateReceivableCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("mark-overdue")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<int>> MarkOverdue(CancellationToken ct)
    {
        var result = await _sender.Send(new MarkOverdueReceivablesCommand(), ct);
        return ToActionResult(result);
    }
}
