using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.ImportJobs;
using Anaya.Integration.Application.Queries.ImportJobs;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Bulk import jobs (masters or transactions from a file). Reads need
/// integration.read, writes need integration.write. A job is tracked
/// through its lifecycle here; the file itself is never read or parsed
/// by this service — the row counts are reported by whatever runs the
/// import. Creation of a job emits nothing; the job starting is the
/// business event.
/// </summary>
[Route("api/import-jobs")]
public sealed class ImportJobsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ImportJobsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<ImportJobResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? source = null, [FromQuery] string? entityType = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListImportJobsQuery(new PaginationParams(page, pageSize),
                source, entityType, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<ImportJobResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetImportJobByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ImportJobResponse>> Create(
        [FromBody] CreateImportJobRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateImportJobCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/start")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ImportJobResponse>> Start(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new StartImportJobCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/progress")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ImportJobResponse>> UpdateProgress(Guid id,
        [FromBody] UpdateImportJobProgressRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateImportJobProgressCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/complete")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ImportJobResponse>> Complete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CompleteImportJobCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/fail")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<ImportJobResponse>> Fail(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new FailImportJobCommand(id), ct);
        return ToActionResult(result);
    }
}
