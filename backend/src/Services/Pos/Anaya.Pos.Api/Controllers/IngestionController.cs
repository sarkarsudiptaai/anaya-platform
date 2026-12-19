using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Ingestion;
using Anaya.Pos.Application.Queries.Ingestion;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Offline ingestion (Slice 5, S-E4.2): the enrolled device uploads its
/// IndexedDB queue in batches and gets a per-document ack/reject.
/// Device actions authenticate with X-Device-Credential + X-Tenant-Id
/// (same as master sync); a user JWT, when also present, records the
/// cashier. The admin ledger read needs pos.read.
/// </summary>
[Route("api/devices/{deviceId:guid}/ingestion")]
public sealed class IngestionController : ApiControllerBase
{
    private readonly ISender _sender;
    private readonly IOverrideableTenantProvider _tenant;

    public IngestionController(ISender sender, IOverrideableTenantProvider tenant)
    {
        _sender = sender;
        _tenant = tenant;
    }

    private void ApplyTenantHeader()
    {
        if (Guid.TryParse(Request.Headers["X-Tenant-Id"].FirstOrDefault(), out var tenantId)
            && tenantId != Guid.Empty)
        {
            _tenant.OverrideTenantId = tenantId;
        }
    }

    private string? Credential => Request.Headers["X-Device-Credential"].FirstOrDefault();

    [HttpPost("batch")]
    [AllowAnonymous]
    public async Task<ActionResult<IngestBatchResponse>> Batch(Guid deviceId,
        [FromBody] IngestBatchRequest request, CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new IngestOfflineBatchCommand(deviceId, Credential, request,
                CurrentActor()), ct));
    }

    [HttpGet("status")]
    [AllowAnonymous]
    public async Task<ActionResult<IngestionStatusResponse>> Status(Guid deviceId,
        CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new IngestionStatusQuery(deviceId, Credential), ct));
    }

    [HttpGet("policy")]
    [AllowAnonymous]
    public async Task<ActionResult<OfflinePolicyResponse>> Policy(Guid deviceId,
        CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new OfflinePolicyQuery(deviceId, Credential), ct));
    }
}

/// <summary>Admin read of the ingestion ledger (head-office visibility).</summary>
[Route("api/offline-ingestions")]
public sealed class OfflineIngestionsController : ApiControllerBase
{
    private readonly ISender _sender;
    public OfflineIngestionsController(ISender sender) => _sender = sender;

    [HttpGet]
    [RequirePermission("pos.read")]
    public async Task<ActionResult<PagedResult<OfflineIngestionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? deviceId = null, [FromQuery] string? status = null,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new ListIngestionsQuery(
            new PaginationParams(page, pageSize), deviceId, status,
            CurrentActor()), ct));
}
