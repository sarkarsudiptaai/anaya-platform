using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Queries.Devices;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Device provisioning + master sync (Slice 4, S-E3.1–S-E3.4).
/// Admin actions need a user JWT (pos.device.read/manage, store-scoped).
/// Device actions (enrol/heartbeat/snapshot/delta/ack) authenticate with
/// the device credential (X-Device-Credential) plus X-Tenant-Id — the
/// tenant id is not a secret, the credential is; only its hash is stored.
/// Enrolment code and credential are each returned exactly once.
/// </summary>
[Route("api/devices")]
public sealed class DevicesController : ApiControllerBase
{
    private readonly ISender _sender;
    private readonly IOverrideableTenantProvider _tenant;

    public DevicesController(ISender sender, IOverrideableTenantProvider tenant)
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

    [HttpGet]
    [RequirePermission("pos.device.read")]
    public async Task<ActionResult<PagedResult<DeviceResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? storeId = null, [FromQuery] string? status = null,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new ListDevicesQuery(
            new PaginationParams(page, pageSize), storeId, status, CurrentActor()), ct));

    [HttpGet("fleet")]
    [RequirePermission("pos.device.read")]
    public async Task<ActionResult<IReadOnlyList<DeviceHealthResponse>>> Fleet(
        [FromQuery] Guid? storeId = null, CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new FleetHealthQuery(storeId, CurrentActor()), ct));

    [HttpPost]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<CreateDeviceResponse>> Create(
        [FromBody] CreateDeviceRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateDeviceCommand(request, CurrentActor()), ct);
        return result.IsFailure
            ? ToActionResult(result)
            : CreatedAtAction(nameof(List), new { }, result.Value);
    }

    [HttpPost("enrol")]
    [AllowAnonymous]
    public async Task<ActionResult<EnrolDeviceResponse>> Enrol(
        [FromBody] EnrolDeviceRequest request, CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(new EnrolDeviceCommand(request), ct));
    }

    [HttpPost("{id:guid}/revoke")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<DeviceResponse>> Revoke(Guid id,
        [FromBody] RevokeDeviceRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new RevokeDeviceCommand(id, request, CurrentActor()), ct));

    [HttpPost("{id:guid}/reissue-enrolment")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<CreateDeviceResponse>> Reissue(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new ReissueEnrolmentCommand(id, CurrentActor()), ct));

    [HttpPut("{id:guid}/price-list")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<DeviceResponse>> AssignPriceList(Guid id,
        [FromBody] AssignPriceListRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new AssignDevicePriceListCommand(id, request, CurrentActor()), ct));

    [HttpPost("{id:guid}/heartbeat")]
    [AllowAnonymous]
    public async Task<ActionResult<DeviceResponse>> Heartbeat(Guid id,
        [FromBody] HeartbeatRequest request, CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new HeartbeatCommand(id, Credential, request), ct));
    }

    [HttpGet("{id:guid}/sync/snapshot")]
    [AllowAnonymous]
    public async Task<ActionResult<MasterSnapshotResponse>> Snapshot(Guid id,
        CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new PullSnapshotCommand(id, Credential), ct));
    }

    [HttpGet("{id:guid}/sync/delta")]
    [AllowAnonymous]
    public async Task<ActionResult<MasterDeltaResponse>> Delta(Guid id,
        [FromQuery] long sinceVersion = 0, [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new PullDeltaCommand(id, Credential, sinceVersion, limit), ct));
    }

    [HttpPost("{id:guid}/sync/ack")]
    [AllowAnonymous]
    public async Task<ActionResult<AckPackResponse>> Ack(Guid id,
        [FromBody] AckPackRequest request, CancellationToken ct)
    {
        ApplyTenantHeader();
        return ToActionResult(await _sender.Send(
            new AckPackCommand(id, Credential, request), ct));
    }
}

/// <summary>Store assortment + store price-list assignment (S-E3.3,
/// S-E2.11 remainder). Writes need pos.device.manage (store master data),
/// reads pos.device.read; both store-scoped.</summary>
[Route("api/store-masters")]
public sealed class StoreMastersController : ApiControllerBase
{
    private readonly ISender _sender;
    public StoreMastersController(ISender sender) => _sender = sender;

    [HttpPut("assortment")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<AssortmentResponse>> SetAssortment(
        [FromBody] SetAssortmentRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new SetAssortmentCommand(request, CurrentActor()), ct));

    [HttpGet("assortment")]
    [RequirePermission("pos.device.read")]
    public async Task<ActionResult<PagedResult<AssortmentResponse>>> ListAssortment(
        [FromQuery] Guid storeId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, [FromQuery] string? status = null,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(new ListAssortmentQuery(
            new PaginationParams(page, pageSize), storeId, status, CurrentActor()), ct));

    [HttpPut("price-list")]
    [RequirePermission("pos.device.manage")]
    public async Task<ActionResult<StorePriceListResponse>> AssignPriceList(
        [FromBody] AssignStorePriceListRequest request, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new AssignStorePriceListCommand(request, CurrentActor()), ct));

    [HttpGet("price-list")]
    [RequirePermission("pos.device.read")]
    public async Task<ActionResult<StorePriceListResponse>> GetPriceList(
        [FromQuery] Guid storeId, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new GetStorePriceListQuery(storeId, CurrentActor()), ct));
}
