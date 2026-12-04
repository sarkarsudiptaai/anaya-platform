using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.ReportSnapshots;
using Anaya.Reporting.Application.Queries.ReportSnapshots;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// Computed report instances (collection report_snapshots): the values of
/// one report's KPIs for one period and dimension cut, as they stood when
/// last computed. Snapshots are history — never deleted by the API; a
/// recompute overwrites. Reads need reporting.read, recompute needs
/// reporting.write.
/// </summary>
[Route("api/report-snapshots")]
public sealed class ReportSnapshotsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReportSnapshotsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<ReportSnapshotResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? reportId = null, [FromQuery] string? period = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReportSnapshotsQuery(new PaginationParams(page, pageSize), reportId, period, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<ReportSnapshotResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReportSnapshotQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("recompute")]
    [RequirePermission("reporting.write")]
    public async Task<ActionResult<ReportSnapshotResponse>> Recompute(
        [FromBody] RecomputeReportRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RecomputeReportCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
