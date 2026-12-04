using Anaya.Production.Application;
using Anaya.Production.Application.Commands.SubcontractOrders;
using Anaya.Production.Application.Queries.SubcontractOrders;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Orders sent to a subcontractor to make goods against a work order.
/// Reads need production.read, writes need production.write.
/// Lifecycle: DRAFT → SENT → RECEIVED → CLOSED, or CANCELLED.
/// </summary>
[Route("api/subcontract-orders")]
public sealed class SubcontractOrdersController : ApiControllerBase
{
    private readonly ISender _sender;

    public SubcontractOrdersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<SubcontractOrderResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? subcontractorId = null, [FromQuery] Guid? woId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSubcontractOrdersQuery(new PaginationParams(page, pageSize), subcontractorId, woId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<SubcontractOrderResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSubcontractOrderByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractOrderResponse>> Create([FromBody] CreateSubcontractOrderRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSubcontractOrderCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/send")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractOrderResponse>> Send(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SendSubcontractOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-received")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractOrderResponse>> MarkReceived(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkSubcontractOrderReceivedCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractOrderResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseSubcontractOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<SubcontractOrderResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelSubcontractOrderCommand(id), ct);
        return ToActionResult(result);
    }
}
