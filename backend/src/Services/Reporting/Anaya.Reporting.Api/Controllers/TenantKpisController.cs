using Anaya.Reporting.Application;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>Slice 11 tenant KPI definitions (S-E9.15).</summary>
[Route("api/tenant-kpis")]
public sealed class TenantKpisController(ISender sender) : ApiControllerBase
{
    public sealed record CreateRequest(string Code, string Name, string Formula,
        IReadOnlyList<string>? Dimensions, string? Unit, string? ExportSchedule);
    public sealed record UpdateRequest(string Name, string Formula,
        IReadOnlyList<string>? Dimensions, string? Unit, string? ExportSchedule);
    public sealed record ExportRequest(IReadOnlyList<string> Periods);

    [HttpGet, RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<TenantKpiDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListTenantKpisQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost, RequirePermission("reporting.write")]
    public async Task<ActionResult<TenantKpiDto>> Create([FromBody] CreateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateTenantKpiCommand(r.Code, r.Name, r.Formula,
            r.Dimensions, r.Unit, r.ExportSchedule), ct));

    [HttpPut("{id:guid}"), RequirePermission("reporting.write")]
    public async Task<ActionResult<TenantKpiDto>> Update(Guid id, [FromBody] UpdateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpdateTenantKpiCommand(id, r.Name, r.Formula,
            r.Dimensions, r.Unit, r.ExportSchedule), ct));

    [HttpGet("{code}/compute"), RequirePermission("reporting.read")]
    public async Task<ActionResult<TenantKpiComputeDto>> Compute(string code, [FromQuery] string period, CancellationToken ct)
        => ToActionResult(await sender.Send(new ComputeTenantKpiQuery(code, period), ct));

    [HttpPost("{code}/export"), RequirePermission("reporting.read")]
    public async Task<ActionResult<string>> Export(string code, [FromBody] ExportRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new ExportTenantKpiQuery(code, r.Periods), ct));
}
