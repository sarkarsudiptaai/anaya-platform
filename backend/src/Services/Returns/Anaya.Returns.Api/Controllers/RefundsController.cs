using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Refunds;
using Anaya.Returns.Application.Queries.Refunds;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Returns.Api.Controllers;

/// <summary>
/// Refunds: money back to the customer. Approval is separate from processing,
/// so a refund can be held for review (anomaly A03 refund fraud): PENDING →
/// APPROVED → PROCESSED, FAILED from PENDING or APPROVED. Processing a refund
/// is what marks the return REFUNDED. Refunds are audit records — never
/// updated or deleted. Reads need returns.read, writes need returns.write.
/// </summary>
[Route("api/returns/{returnId:guid}/refunds")]
public sealed class RefundsController : ApiControllerBase
{
    private readonly ISender _sender;

    public RefundsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<PagedResult<RefundResponse>>> List(Guid returnId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListRefundsQuery(returnId, new PaginationParams(page, pageSize), status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<RefundResponse>> Get(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new GetRefundByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<RefundResponse>> Create(Guid returnId,
        [FromBody] CreateRefundRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateRefundCommand(returnId, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { returnId, id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<RefundResponse>> Approve(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new ApproveRefundCommand(returnId, id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/process")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<RefundResponse>> Process(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new ProcessRefundCommand(returnId, id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/fail")]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<RefundResponse>> Fail(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new FailRefundCommand(returnId, id), ct);
        return ToActionResult(result);
    }
}
