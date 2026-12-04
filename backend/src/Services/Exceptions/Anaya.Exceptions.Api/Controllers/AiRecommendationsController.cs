using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.AiRecommendations;
using Anaya.Exceptions.Application.Queries.AiRecommendations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// AI recommendations that would change stock, price, payment or financial
/// records. Reads need exceptions.read, writes need exceptions.write.
/// Lifecycle: PENDING → APPROVED / REJECTED → EXECUTED. The human-approval
/// non-negotiable lives here: approval does NOT apply the recommendation —
/// it creates a follow-on document elsewhere. The approver/rejector is the
/// authenticated user, taken from the JWT sub claim (the Procurement
/// approver pattern), never from the request body. EXECUTED is recorded by
/// the system that created the follow-on document, through mark-executed.
/// </summary>
[Route("api/ai-recommendations")]
public sealed class AiRecommendationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public AiRecommendationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<PagedResult<AiRecommendationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? recommendationType = null, [FromQuery] Guid? entityId = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListAiRecommendationsQuery(new PaginationParams(page, pageSize),
                recommendationType, entityId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("exceptions.read")]
    public async Task<ActionResult<AiRecommendationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetAiRecommendationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AiRecommendationResponse>> Create(
        [FromBody] CreateAiRecommendationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateAiRecommendationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AiRecommendationResponse>> Approve(Guid id,
        [FromBody] AiRecommendationDecisionRequest? request = null, CancellationToken ct = default)
    {
        var approver = CurrentUserId();
        if (approver.IsFailure)
        {
            return ToActionResult(approver);
        }

        var result = await _sender.Send(
            new ApproveAiRecommendationCommand(id, approver.Value, request?.Reason), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AiRecommendationResponse>> Reject(Guid id,
        [FromBody] AiRecommendationDecisionRequest? request = null, CancellationToken ct = default)
    {
        var approver = CurrentUserId();
        if (approver.IsFailure)
        {
            return ToActionResult(approver);
        }

        var result = await _sender.Send(
            new RejectAiRecommendationCommand(id, approver.Value, request?.Reason), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-executed")]
    [RequirePermission("exceptions.write")]
    public async Task<ActionResult<AiRecommendationResponse>> MarkExecuted(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkExecutedAiRecommendationCommand(id), ct);
        return ToActionResult(result);
    }

    /// <summary>
    /// Optional reason for an approve/reject decision, recorded on the
    /// AiApproval row. The decision-maker is the authenticated user, not
    /// this body.
    /// </summary>
    public sealed record AiRecommendationDecisionRequest(string? Reason);
}
