using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.Budgets;
using Anaya.Finance.Application.Queries.Budgets;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Budgets: approved or draft budgets per fiscal year and module. Reads need
/// finance.read, writes need finance.write. Lifecycle: DRAFT → APPROVED.
/// A budget is a planning figure only — no enforcement is invented, and
/// approval is a recorded decision. Fiscal year naming and the module list
/// come from the master-data freeze; nothing is seeded here.
/// </summary>
[Route("api/budgets")]
public sealed class BudgetsController : ApiControllerBase
{
    private readonly ISender _sender;

    public BudgetsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<BudgetResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? fiscalYear = null, [FromQuery] string? module = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListBudgetsQuery(new PaginationParams(page, pageSize), fiscalYear,
                module, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<BudgetResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetBudgetByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BudgetResponse>> Create(
        [FromBody] CreateBudgetRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateBudgetCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BudgetResponse>> Update(Guid id,
        [FromBody] UpdateBudgetRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateBudgetCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<BudgetResponse>> Approve(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ApproveBudgetCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteBudgetCommand(id), ct);
        return ToActionResult(result);
    }
}
