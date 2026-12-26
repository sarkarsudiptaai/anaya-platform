using Anaya.Reporting.Application.Engines;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// Slice 13 Reporting completion (S-E14.9–S-E14.12): D8 coverage with
/// unfed KPIs named, named-KPI compute with completeness, recompute,
/// snapshot freshness, exactly-once rebuild check, report schedules as
/// delivery intents (Integration sends in Slice 14).
/// </summary>
[Route("api/engines")]
public sealed class ReportingEnginesController : ApiControllerBase
{
    private readonly ReportingEnginesService _service;
    public ReportingEnginesController(ReportingEnginesService service) => _service = service;

    [HttpGet("coverage")]
    [RequirePermission("reporting.read")]
    public IActionResult Coverage() => Ok(_service.Coverage());

    [HttpPost("kpi/compute")]
    [RequirePermission("reporting.read")]
    public IActionResult Compute([FromBody] KpiComputeRequest request) =>
        Ok(_service.Compute(request));

    [HttpPost("recompute")]
    [RequirePermission("reporting.snapshot.manage")]
    public async Task<IActionResult> Recompute([FromQuery] string period,
        CancellationToken ct) => Ok(await _service.RecomputeAsync(period, ct));

    [HttpGet("freshness")]
    [RequirePermission("reporting.read")]
    public async Task<IActionResult> Freshness([FromQuery] int maxAgeHours = 24,
        CancellationToken ct = default) =>
        Ok(await _service.FreshnessAsync(maxAgeHours, ct));

    [HttpPost("rebuild-check")]
    [RequirePermission("reporting.snapshot.manage")]
    public IActionResult RebuildCheck([FromBody] RebuildCheckRequest request) =>
        Ok(_service.RebuildCheck(request.EventIds, request.EventType));

    [HttpGet("schedules")]
    [RequirePermission("reporting.read")]
    public async Task<IActionResult> Schedules(CancellationToken ct) =>
        Ok(await _service.ListSchedulesAsync(ct));

    [HttpPost("schedules")]
    [RequirePermission("reporting.snapshot.manage")]
    public async Task<IActionResult> CreateSchedule(
        [FromBody] ReportScheduleRequest request, CancellationToken ct) =>
        ToActionResult(await _service.CreateScheduleAsync(request, ct));

    [HttpPost("schedules/{id:guid}/deactivate")]
    [RequirePermission("reporting.snapshot.manage")]
    public async Task<IActionResult> DeactivateSchedule(Guid id, CancellationToken ct) =>
        ToActionResult(await _service.DeactivateScheduleAsync(id, ct));

    [HttpPost("schedules/{id:guid}/reactivate")]
    [RequirePermission("reporting.snapshot.manage")]
    public async Task<IActionResult> ReactivateSchedule(Guid id,
        [FromQuery] DateTimeOffset? nextDueAt, CancellationToken ct) =>
        ToActionResult(await _service.ReactivateScheduleAsync(id, nextDueAt, ct));

    [HttpPost("schedules/run-due")]
    [RequirePermission("reporting.snapshot.manage")]
    public async Task<IActionResult> RunDue(CancellationToken ct) =>
        Ok(await _service.RunDueSchedulesAsync(ct));
}

public sealed record RebuildCheckRequest(string EventType,
    IReadOnlyList<string> EventIds);
