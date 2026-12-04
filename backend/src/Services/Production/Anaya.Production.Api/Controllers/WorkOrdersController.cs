using Anaya.Production.Application;
using Anaya.Production.Application.Commands.WorkOrders;
using Anaya.Production.Application.Queries.WorkOrders;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Production.Api.Controllers;

/// <summary>
/// Work orders. Reads need production.read, writes need production.write.
/// Lifecycle: DRAFT → RELEASED → IN_PROGRESS → QC_PENDING → COMPLETED →
/// CLOSED, or CANCELLED from DRAFT/RELEASED. Finished goods are received
/// only after quality check.
/// </summary>
[Route("api/work-orders")]
public sealed class WorkOrdersController : ApiControllerBase
{
    private readonly ISender _sender;

    public WorkOrdersController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("production.read")]
    public async Task<ActionResult<PagedResult<WorkOrderResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? fgSkuId = null, [FromQuery] Guid? bomId = null,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListWorkOrdersQuery(new PaginationParams(page, pageSize), fgSkuId, bomId, status, search), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("production.read")]
    public async Task<ActionResult<WorkOrderResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetWorkOrderByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Create([FromBody] CreateWorkOrderRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateWorkOrderCommand(request), ct);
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

    [HttpPost("{id:guid}/release")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Release(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReleaseWorkOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartWorkOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/submit-for-qc")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> SubmitForQc(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SubmitWorkOrderForQcCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteWorkOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/close")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Close(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CloseWorkOrderCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("production.write")]
    public async Task<ActionResult<WorkOrderResponse>> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelWorkOrderCommand(id), ct);
        return ToActionResult(result);
    }
}
