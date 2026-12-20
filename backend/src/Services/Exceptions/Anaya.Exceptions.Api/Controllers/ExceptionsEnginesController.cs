using Anaya.Exceptions.Application.Engines;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Exceptions.Api.Controllers;

/// <summary>
/// Slice 13 deterministic detection + human gate (S-E14.5–S-E14.8,
/// S-E11.12): configurable rules, evaluate → case with severity/SLA,
/// approvals inbox, maker-checker executions with rollback, hash-chained
/// audit ingest/verify. Future home-grown C# SLM agents (chatbot / AI
/// search over content and text are later use cases) submit proposals
/// here as callers; nothing executes without human approval.
/// </summary>
[Route("api/engines")]
public sealed class ExceptionsEnginesController : ApiControllerBase
{
    private readonly ExceptionsEnginesService _service;
    public ExceptionsEnginesController(ExceptionsEnginesService service) => _service = service;

    [HttpGet("rules")]
    [RequirePermission("exceptions.read")]
    public async Task<IActionResult> Rules(CancellationToken ct) =>
        Ok(await _service.ListRulesAsync(ct));

    [HttpPost("rules")]
    [RequirePermission("exceptions.rule.manage")]
    public async Task<IActionResult> UpsertRule(
        [FromBody] DetectionRuleRequest request, CancellationToken ct) =>
        ToActionResult(await _service.UpsertRuleAsync(request, ct));

    [HttpPost("evaluate")]
    [RequirePermission("exceptions.write")]
    public async Task<IActionResult> Evaluate(
        [FromBody] EvaluateRequest request, CancellationToken ct) =>
        ToActionResult(await _service.EvaluateAsync(request, ct));

    [HttpPost("sla-sweep")]
    [RequirePermission("exceptions.write")]
    public async Task<IActionResult> SlaSweep([FromQuery] int autoCloseAfterDays = 7,
        CancellationToken ct = default) =>
        Ok(await _service.SlaSweepAsync(autoCloseAfterDays, ct));

    [HttpGet("approvals-inbox")]
    [RequirePermission("exceptions.read")]
    public async Task<IActionResult> Inbox(CancellationToken ct) =>
        Ok(await _service.ApprovalsInboxAsync(ct));

    [HttpGet("executions")]
    [RequirePermission("exceptions.read")]
    public async Task<IActionResult> Executions([FromQuery] string? status,
        CancellationToken ct) => Ok(await _service.ListExecutionsAsync(status, ct));

    [HttpPost("executions")]
    [RequirePermission("exceptions.write")]
    public async Task<IActionResult> Propose(
        [FromBody] ProposeExecutionRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _service.ProposeAsync(request, actor.Value, ct));
    }

    [HttpPost("executions/{id:guid}/approve")]
    [RequirePermission("exceptions.execute.approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _service.DecideAsync(id, true, actor.Value, ct));
    }

    [HttpPost("executions/{id:guid}/reject")]
    [RequirePermission("exceptions.execute.approve")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _service.DecideAsync(id, false, actor.Value, ct));
    }

    [HttpPost("executions/{id:guid}/execute")]
    [RequirePermission("exceptions.execute.approve")]
    public async Task<IActionResult> Execute(Guid id, CancellationToken ct) =>
        ToActionResult(await _service.ExecuteAsync(id, false, ct));

    [HttpPost("executions/{id:guid}/rollback")]
    [RequirePermission("exceptions.execute.approve")]
    public async Task<IActionResult> Rollback(Guid id, CancellationToken ct) =>
        ToActionResult(await _service.ExecuteAsync(id, true, ct));

    [HttpPost("audit/ingest")]
    [RequirePermission("exceptions.write")]
    public async Task<IActionResult> IngestAudit(
        [FromBody] AuditIngestRequest request, CancellationToken ct) =>
        ToActionResult(await _service.IngestAuditAsync(request, ct));

    [HttpGet("audit/verify")]
    [RequirePermission("exceptions.read")]
    public async Task<IActionResult> VerifyAudit(CancellationToken ct) =>
        Ok(await _service.VerifyAuditChainAsync(ct));
}
