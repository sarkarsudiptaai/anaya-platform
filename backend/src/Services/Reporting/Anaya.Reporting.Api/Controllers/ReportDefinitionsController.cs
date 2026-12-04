using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Queries.Definitions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// The D8 report catalog as data (24 reports R01–R24, seeded per tenant).
/// Read-only at runtime — definitions are never created, updated or
/// deleted through the API. Reads need reporting.read.
/// </summary>
[Route("api/report-definitions")]
public sealed class ReportDefinitionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ReportDefinitionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<ReportDefinitionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? owner = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListReportDefinitionsQuery(new PaginationParams(page, pageSize), owner), ct);
        return ToActionResult(result);
    }

    [HttpGet("{reportId}")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<ReportDefinitionResponse>> Get(string reportId, CancellationToken ct)
    {
        var result = await _sender.Send(new GetReportDefinitionQuery(reportId), ct);
        return ToActionResult(result);
    }
}
