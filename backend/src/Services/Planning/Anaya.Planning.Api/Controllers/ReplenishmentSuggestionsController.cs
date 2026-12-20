using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Replenishment;
using Anaya.Planning.Application.Commands.ReplenishmentSuggestions;
using Anaya.Planning.Application.Queries.ReplenishmentSuggestions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// System-suggested replenishment quantities. Reads need planning.read,
/// writes need planning.write. Lifecycle: PENDING → APPROVED / REJECTED,
/// APPROVED → ORDERED. A suggestion never orders stock by itself — approval
/// creates a follow-on purchase order elsewhere, which this service only
/// records (MarkOrdered). The approver is the authenticated user (JWT sub).
/// </summary>
[Route("api/replenishment-suggestions")]
public sealed class ReplenishmentSuggestionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReplenishmentSuggestionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<ReplenishmentSuggestionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReplenishmentSuggestionsQuery(new PaginationParams(page, pageSize), skuId, storeId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<ReplenishmentSuggestionResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReplenishmentSuggestionByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ReplenishmentSuggestionResponse>> Create(
        [FromBody] CreateReplenishmentSuggestionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReplenishmentSuggestionCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ReplenishmentSuggestionResponse>> Approve(Guid id, CancellationToken ct)
    {
        var approver = CurrentUserId();
        if (approver.IsFailure)
        {
            return ToActionResult(approver);
        }

        var result = await _sender.Send(new ApproveReplenishmentSuggestionCommand(id, approver.Value), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ReplenishmentSuggestionResponse>> Reject(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new RejectReplenishmentSuggestionCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-ordered")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ReplenishmentSuggestionResponse>> MarkOrdered(Guid id,
        [FromBody] MarkOrderedRequest? request, CancellationToken ct)
    {
        var result = await _sender.Send(
            new MarkOrderedReplenishmentSuggestionCommand(id, request?.LinkedDocumentId), ct);
        return ToActionResult(result);
    }

    /// <summary>S-E8.4 parameters config.</summary>
    [HttpGet("parameters")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<IReadOnlyList<ReplenishmentParameterResponse>>> Parameters(
        [FromQuery] Guid? storeId = null, CancellationToken ct = default)
        => ToActionResult(await _sender.Send(new ListReplenishmentParametersQuery(storeId), ct));

    [HttpPost("parameters")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ReplenishmentParameterResponse>> UpsertParameter(
        [FromBody] UpsertReplenishmentParameterRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new UpsertReplenishmentParameterCommand(request), ct));

    /// <summary>S-E8.5 signal evaluation from ATP/in-transit snapshot.</summary>
    [HttpPost("evaluate-signal")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<EvaluateReplenishmentSignalResponse>> EvaluateSignal(
        [FromBody] EvaluateReplenishmentSignalRequest request, CancellationToken ct)
        => ToActionResult(await _sender.Send(new EvaluateReplenishmentSignalCommand(request), ct));

    [HttpDelete("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteReplenishmentSuggestionCommand(id), ct);
        return ToActionResult(result);
    }
}
