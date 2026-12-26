using Anaya.Planning.Application.Engines;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Slice 13 deterministic planning engines (S-E14.1–S-E14.4): actuals
/// ingestion, rule-based forecast runs with explain, WAPE/Bias accuracy,
/// shared calendar, OTB WARN/BLOCK commitments, forecast-driven
/// replenishment (PENDING for human approval), assortment allocation feed.
/// No model is called; future C# SLM agents are API callers, not engines.
/// </summary>
[Route("api/engines")]
public sealed class PlanningEnginesController : ApiControllerBase
{
    private readonly PlanningEnginesService _service;
    public PlanningEnginesController(PlanningEnginesService service) => _service = service;

    [HttpPost("actuals")]
    [RequirePermission("planning.write")]
    public async Task<IActionResult> RecordActual(
        [FromBody] RecordActualRequest request, CancellationToken ct) =>
        ToActionResult(await _service.RecordActualAsync(request, ct));

    [HttpPost("forecast/run")]
    [RequirePermission("planning.engine.run")]
    public async Task<IActionResult> RunForecast(
        [FromBody] RunForecastRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _service.RunForecastAsync(request, actor.Value, ct));
    }

    [HttpGet("forecast/accuracy")]
    [RequirePermission("planning.read")]
    public async Task<IActionResult> Accuracy([FromQuery] Guid skuId,
        [FromQuery] Guid storeId, CancellationToken ct) =>
        Ok(await _service.AccuracyAsync(skuId, storeId, ct));

    [HttpPost("calendar")]
    [RequirePermission("planning.write")]
    public async Task<IActionResult> CreateCalendar(
        [FromBody] CalendarPeriodRequest request, CancellationToken ct) =>
        ToActionResult(await _service.CreateCalendarPeriodAsync(request, ct));

    [HttpGet("calendar")]
    [RequirePermission("planning.read")]
    public async Task<IActionResult> Calendar(CancellationToken ct) =>
        Ok(await _service.ListCalendarPeriodsAsync(ct));

    [HttpPost("otb/commit")]
    [RequirePermission("planning.otb.commit")]
    public async Task<IActionResult> CommitOtb(
        [FromBody] OtbCommitRequest request, CancellationToken ct) =>
        ToActionResult(await _service.CommitOtbAsync(request, ct));

    [HttpGet("otb/commitments")]
    [RequirePermission("planning.read")]
    public async Task<IActionResult> OtbCommitments(
        [FromQuery] Guid? otbBudgetId, [FromQuery] string? status,
        CancellationToken ct) =>
        Ok(await _service.ListOtbCommitmentsAsync(otbBudgetId, status, ct));

    [HttpPost("otb/commitments/{id:guid}/release")]
    [RequirePermission("planning.otb.commit")]
    public async Task<IActionResult> ReleaseOtb(Guid id, CancellationToken ct) =>
        ToActionResult(await _service.ReleaseOtbAsync(id, ct));

    [HttpPost("replenishment/compute")]
    [RequirePermission("planning.engine.run")]
    public async Task<IActionResult> ComputeReplenishment(
        [FromBody] ReplenishmentComputeRequest request, CancellationToken ct) =>
        ToActionResult(await _service.ComputeReplenishmentAsync(request, ct));

    [HttpGet("assortment-feed")]
    [RequirePermission("planning.read")]
    public async Task<IActionResult> AssortmentFeed([FromQuery] Guid skuId,
        [FromQuery] decimal totalQty, CancellationToken ct) =>
        Ok(await _service.AssortmentFeedAsync(skuId, totalQty, ct));
}
