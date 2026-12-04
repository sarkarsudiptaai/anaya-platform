using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.Settlements;
using Anaya.Finance.Application.Queries.Settlements;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Settlements: day-end / payment settlement runs. Reads need finance.read,
/// writes need finance.write. Lifecycle: DRAFT → COMPLETED / FAILED.
/// Completion is a recorded decision, not a computed proof — the DDL gives
/// settlements no line items. Reconciliation is a separate explicit step
/// (reconciled flag), not implied by completion.
/// </summary>
[Route("api/settlements")]
public sealed class SettlementsController : ApiControllerBase
{
    private readonly ISender _sender;

    public SettlementsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<SettlementResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? method = null,
        [FromQuery] bool? reconciled = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSettlementsQuery(new PaginationParams(page, pageSize), status,
                method, reconciled), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<SettlementResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSettlementByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<SettlementResponse>> Create(
        [FromBody] CreateSettlementRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSettlementCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<SettlementResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteSettlementCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/fail")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<SettlementResponse>> Fail(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new FailSettlementCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reconcile")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<SettlementResponse>> Reconcile(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReconcileSettlementCommand(id), ct);
        return ToActionResult(result);
    }
}
