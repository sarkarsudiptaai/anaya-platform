using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.OtbBudgets;
using Anaya.Planning.Application.Queries.OtbBudgets;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Open-to-buy budgets per period and category. Reads need planning.read,
/// writes need planning.write. A budget is a planning figure only — the DDL
/// carries no cap, so none is enforced. Spending is recorded against it;
/// recording spending never blocks on the remaining amount.
/// </summary>
[Route("api/otb-budgets")]
public sealed class OtbBudgetsController : ApiControllerBase
{
    private readonly ISender _sender;

    public OtbBudgetsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<OtbBudgetResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? period = null, [FromQuery] Guid? categoryId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListOtbBudgetsQuery(new PaginationParams(page, pageSize), period, categoryId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<OtbBudgetResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetOtbBudgetByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<OtbBudgetResponse>> Create(
        [FromBody] CreateOtbBudgetRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateOtbBudgetCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<OtbBudgetResponse>> Update(Guid id,
        [FromBody] UpdateOtbBudgetRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateOtbBudgetCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/record-spending")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<OtbBudgetResponse>> RecordSpending(Guid id,
        [FromBody] RecordOtbSpendingRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RecordOtbSpendingCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteOtbBudgetCommand(id), ct);
        return ToActionResult(result);
    }
}
