using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Handheld;
using Anaya.Pos.Application.Queries.Handheld;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Handheld scanning surface (Slice 7, S-E6.6–S-E6.8): task inbox per
/// device/operator, label print queue (placeholder printer — jobs queue
/// with payload, PRINTED only on confirmation, reprint linked), and scan
/// price-check from the master pack. Actor from JWT, store-scoped.
/// </summary>
[Route("api/handheld")]
public sealed class HandheldController : ApiControllerBase
{
    private readonly ISender _sender;
    public HandheldController(ISender sender) => _sender = sender;

    [HttpGet("tasks")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<PagedResult<HandheldTaskResponse>>> ListTasks(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? deviceId = null,
        [FromQuery] string? status = null, CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new ListHandheldTasksQuery(
            new PaginationParams(page, pageSize), storeId, deviceId, status,
            CurrentActor()), ct));

    [HttpPost("tasks")]
    [RequirePermission("pos.handheld.manage")]
    public async Task<ActionResult<HandheldTaskResponse>> CreateTask(
        [FromBody] CreateHandheldTaskRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(
            new CreateHandheldTaskCommand(request, CurrentActor()), ct);
        return result.IsFailure
            ? ToActionResult(result)
            : CreatedAtAction(nameof(ListTasks), new { }, result.Value);
    }

    [HttpPost("tasks/{id:guid}/claim")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<HandheldTaskResponse>> Claim(Guid id,
        [FromBody] ClaimHandheldTaskRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ClaimHandheldTaskCommand(id, request, CurrentActor()), ct));

    [HttpPost("tasks/{id:guid}/progress")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<HandheldTaskResponse>> Progress(Guid id,
        [FromBody] HandheldProgressRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ReportHandheldProgressCommand(id, request, CurrentActor()), ct));

    [HttpPost("tasks/{id:guid}/complete")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<HandheldTaskResponse>> Complete(Guid id,
        [FromBody] CompleteHandheldTaskRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new CompleteHandheldTaskCommand(id, request, CurrentActor()), ct));

    [HttpPost("tasks/{id:guid}/cancel")]
    [RequirePermission("pos.handheld.manage")]
    public async Task<ActionResult<HandheldTaskResponse>> Cancel(Guid id,
        [FromBody] CompleteHandheldTaskRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new CancelHandheldTaskCommand(id, request, CurrentActor()), ct));

    [HttpPost("tasks/{id:guid}/release")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<HandheldTaskResponse>> Release(Guid id,
        [FromBody] CompleteHandheldTaskRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ReleaseHandheldTaskCommand(id, request, CurrentActor(),
                User.Claims.Any(c => c.Type == "perm"
                    && c.Value == "pos.handheld.manage")), ct));

    [HttpGet("price-check")]
    [RequirePermission("pos.handheld.read")]
    public async Task<ActionResult<PriceCheckResponse>> PriceCheck(
        [FromQuery] Guid skuId, [FromQuery] Guid storeId,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(
            new PriceCheckQuery(skuId, storeId, CurrentActor()), ct));

    [HttpGet("labels")]
    [RequirePermission("pos.label.print")]
    public async Task<ActionResult<PagedResult<LabelPrintJobResponse>>> ListLabels(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] Guid? storeId = null, [FromQuery] string? status = null,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new ListLabelPrintJobsQuery(
            new PaginationParams(page, pageSize), storeId, status,
            CurrentActor()), ct));

    [HttpPost("labels")]
    [RequirePermission("pos.label.print")]
    public async Task<ActionResult<LabelPrintJobResponse>> QueueLabel(
        [FromBody] CreateLabelPrintJobRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(
            new QueueLabelPrintJobCommand(request, CurrentActor()), ct);
        return result.IsFailure
            ? ToActionResult(result)
            : CreatedAtAction(nameof(ListLabels), new { }, result.Value);
    }

    [HttpPost("labels/{id:guid}/printed")]
    [RequirePermission("pos.label.print")]
    public async Task<ActionResult<LabelPrintJobResponse>> MarkPrinted(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new MarkLabelPrintedCommand(id, CurrentActor()), ct));

    [HttpPost("labels/{id:guid}/failed")]
    [RequirePermission("pos.label.print")]
    public async Task<ActionResult<LabelPrintJobResponse>> MarkFailed(Guid id,
        [FromBody] FailLabelPrintJobRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new MarkLabelFailedCommand(id, request, CurrentActor()), ct));

    [HttpPost("labels/{id:guid}/reprint")]
    [RequirePermission("pos.label.print")]
    public async Task<ActionResult<LabelPrintJobResponse>> Reprint(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ReprintLabelCommand(id, CurrentActor()), ct));
}
