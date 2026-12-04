using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.ReasonCodes;
using Anaya.Inventory.Application.Queries.ReasonCodes;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Inventory.Api.Controllers;

/// <summary>
/// Reason codes used on returns, adjustments, scrap and damage so every stock
/// change has a stated reason. Reads need inventory.read, writes need
/// inventory.write. Delete is guarded — a code in use returns 409.
/// </summary>
[Route("api/reason-codes")]
public sealed class ReasonCodesController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReasonCodesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<PagedResult<ReasonCodeResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? category = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReasonCodesQuery(new PaginationParams(page, pageSize), category), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("inventory.read")]
    public async Task<ActionResult<ReasonCodeResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReasonCodeByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<ReasonCodeResponse>> Create(
        [FromBody] CreateReasonCodeRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateReasonCodeCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult<ReasonCodeResponse>> Update(Guid id,
        [FromBody] UpdateReasonCodeRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateReasonCodeCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("inventory.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteReasonCodeCommand(id), ct);
        return ToActionResult(result);
    }
}
