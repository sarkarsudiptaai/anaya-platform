using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Queries.AiApprovals;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Human approval decisions on AI recommendations. Reads need
/// exceptions.read. There is no create here — an approval row is written
/// by the approve/reject commands on /api/ai-recommendations, in the same
/// unit of work as the recommendation's status change, so the decision and
/// the recommendation can never disagree. Approval rows are never edited
/// or deleted.
/// </summary>
[Route("api/ai-approvals")]
public sealed class AiApprovalsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AiApprovalsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<AiApprovalResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? recommendationId = null, [FromQuery] Guid? approver = null,
        [FromQuery] string? decision = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAiApprovalsQuery(new PaginationParams(page, pageSize),
                recommendationId, approver, decision), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<AiApprovalResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAiApprovalByIdQuery(id), ct);
        return ToActionResult(result);
    }
}
