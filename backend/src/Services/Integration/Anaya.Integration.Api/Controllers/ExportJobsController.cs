using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.ExportJobs;
using Anaya.Integration.Application.Queries.ExportJobs;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Bulk export jobs (masters or reports to a file). Reads need
/// integration.read, writes need integration.write. A job is tracked
/// through its lifecycle here; the file itself is never written by this
/// service — the file location is reported by whatever runs the export.
/// Creation of a job emits nothing; the job starting is the business event.
/// </summary>
[Route("api/export-jobs")]
public sealed class ExportJobsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ExportJobsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<ExportJobResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? entityType = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListExportJobsQuery(new PaginationParams(page, pageSize),
                entityType, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<ExportJobResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetExportJobByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExportJobResponse>> Create(
        [FromBody] CreateExportJobRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateExportJobCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExportJobResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartExportJobCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExportJobResponse>> Complete(Guid id,
        [FromBody] CompleteExportJobRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteExportJobCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/fail")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ExportJobResponse>> Fail(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new FailExportJobCommand(id), ct);
        return ToActionResult(result);
    }
}
