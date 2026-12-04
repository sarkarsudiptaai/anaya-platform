using Anaya.Identity.Application.Commands.ApprovalLimits;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.ApprovalLimits;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Approval limits (how much one role may approve on its own per document type).
/// Needs identity.approval-limits.manage. There is no get-by-id query in
/// Application, so this controller offers create, list (optionally filtered by
/// role), and update only.
/// </summary>
[RequirePermission("identity.approval-limits.manage")]
public sealed class ApprovalLimitsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ApprovalLimitsController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateApprovalLimitRequest(
        Guid RoleId,
        string DocumentType,
        decimal? MaxAmount,
        bool RequiresChecker = true);

    public sealed record UpdateApprovalLimitRequest(decimal? MaxAmount, bool RequiresChecker);

    [HttpPost]
    public async Task<ActionResult<ApprovalLimitDto>> Create([FromBody] CreateApprovalLimitRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateApprovalLimitCommand(
            request.RoleId, request.DocumentType, request.MaxAmount, request.RequiresChecker), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        // No get-by-id endpoint exists for approval limits; point the 201 at the list.
        return CreatedAtAction(nameof(List), new { page = 1, pageSize = 20 }, result.Value);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ApprovalLimitDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] Guid? roleId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListApprovalLimitsQuery(new PaginationParams(page, pageSize), roleId), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ApprovalLimitDto>> Update(Guid id, [FromBody] UpdateApprovalLimitRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateApprovalLimitCommand(id, request.MaxAmount, request.RequiresChecker), ct);
        return ToActionResult(result);
    }
}
