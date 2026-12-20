using System.Text.Json;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Devices;

/// <summary>Slice 4 device provisioning + master sync commands (S-E3.1–S-E3.3,
/// S-E2.11 remainder). Admin actions carry the JWT actor + store scope;
/// device actions authenticate with the device credential instead.</summary>
internal static class DeviceCommandHelpers
{
    public static async Task<Guid?> EffectivePriceListAsync(
        IStorePriceListAssignmentRepository? assignments, EnrolledDevice device,
        CancellationToken ct)
    {
        if (device.PriceListId is not null) return device.PriceListId;
        if (assignments is null) return null;
        var row = (await assignments.ListAsync(a => a.StoreId == device.StoreId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        return row?.PriceListId;
    }

    public static bool IsStale(EnrolledDevice device, long latestVersion,
        DeviceSyncOptions options, DateTimeOffset now) =>
        latestVersion > device.AckedPackVersion
        && (device.AckedAt is null
            || device.AckedAt.Value < now.AddHours(-options.StaleHours));
}

// ---------- Create / enrol / revoke / reissue (S-E3.1) ----------
public sealed record CreateDeviceCommand(CreateDeviceRequest Request, PosActor? Actor = null)
    : ICommand<CreateDeviceResponse>;

public sealed class CreateDeviceCommandValidator : AbstractValidator<CreateDeviceCommand>
{
    public CreateDeviceCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.DeviceType).NotEmpty();
    }
}

public sealed class CreateDeviceCommandHandler
    : IRequestHandler<CreateDeviceCommand, Result<CreateDeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IUnitOfWork _uow;
    private readonly DeviceSyncOptions _options;
    private readonly TimeProvider _clock;
    private readonly IPosAuditLogRepository? _audit;

    public CreateDeviceCommandHandler(IDeviceRepository devices, IUnitOfWork uow,
        DeviceSyncOptions? options = null, TimeProvider? clock = null,
        IPosAuditLogRepository? audit = null)
    {
        _devices = devices; _uow = uow;
        _options = options ?? new DeviceSyncOptions();
        _clock = clock ?? TimeProvider.System; _audit = audit;
    }

    public async Task<Result<CreateDeviceResponse>> Handle(CreateDeviceCommand cmd,
        CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<CreateDeviceResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure) return Result<CreateDeviceResponse>.Failure(scope.Error!);
        if (await _devices.ExistsAsync(d => d.Code == cmd.Request.Code.Trim(), ct))
            return Result<CreateDeviceResponse>.Failure(Errors.Conflict(
                $"Device code {cmd.Request.Code} already exists."));
        // One ACTIVE/PENDING till device per register: two devices claiming
        // one till would make day-open enforcement ambiguous.
        if (cmd.Request.TillId is { } tillId && await _devices.ExistsAsync(
                d => d.TillId == tillId && d.Status != EnrolledDevice.Revoked, ct))
            return Result<CreateDeviceResponse>.Failure(Errors.Conflict(
                "This till already has an enrolled device. Revoke it before enrolling another."));

        var code = DeviceCredentials.GenerateEnrolmentCode();
        var expires = _clock.GetUtcNow().AddHours(_options.EnrolmentHours);
        var created = EnrolledDevice.Create(cmd.Request.StoreId, cmd.Request.TillId,
            cmd.Request.DeviceType, cmd.Request.Code, cmd.Request.Name,
            DeviceCredentials.Hash(code), expires, cmd.Request.PriceListId);
        if (created.IsFailure) return Result<CreateDeviceResponse>.Failure(created.Error!);
        _devices.Add(created.Value!);
        _audit?.Add(PosAuditLog.Create(cmd.Request.StoreId, cmd.Request.TillId,
            actor.Value.UserId, null, "DEVICE_CREATED", "EnrolledDevice",
            created.Value!.Id, null, $"code={created.Value.Code} type={created.Value.DeviceType}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CreateDeviceResponse>.Success(new CreateDeviceResponse(
            DeviceResponse.From(created.Value!), code, expires));
    }
}

public sealed record EnrolDeviceCommand(EnrolDeviceRequest Request)
    : ICommand<EnrolDeviceResponse>;

public sealed class EnrolDeviceCommandValidator : AbstractValidator<EnrolDeviceCommand>
{
    public EnrolDeviceCommandValidator()
    {
        RuleFor(x => x.Request.DeviceCode).NotEmpty();
        RuleFor(x => x.Request.EnrolmentCode).NotEmpty();
    }
}

public sealed class EnrolDeviceCommandHandler
    : IRequestHandler<EnrolDeviceCommand, Result<EnrolDeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public EnrolDeviceCommandHandler(IDeviceRepository devices, IUnitOfWork uow,
        IStorePriceListAssignmentRepository? assignments = null, TimeProvider? clock = null)
    {
        _devices = devices; _uow = uow; _assignments = assignments;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<EnrolDeviceResponse>> Handle(EnrolDeviceCommand cmd,
        CancellationToken ct)
    {
        var device = (await _devices.ListAsync(
            d => d.Code == cmd.Request.DeviceCode.Trim(),
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        // Same error for unknown code / wrong enrolment code / expired:
        // do not leak which devices exist to an unauthenticated caller.
        var now = _clock.GetUtcNow();
        if (device is null || device.Status != EnrolledDevice.Pending
            || device.EnrolmentExpiresAt is null || device.EnrolmentExpiresAt < now
            || !DeviceCredentials.Matches(cmd.Request.EnrolmentCode, device.EnrolmentCodeHash))
        {
            return Result<EnrolDeviceResponse>.Failure(Errors.Unauthorized(
                "Enrolment failed: code unknown, expired, or device not pending enrolment."));
        }
        var credential = DeviceCredentials.GenerateCredential();
        var activated = device.Activate(DeviceCredentials.Hash(credential),
            cmd.Request.AppVersion, cmd.Request.Platform, cmd.Request.Capabilities,
            cmd.Request.PeripheralProfile, now);
        if (activated.IsFailure) return Result<EnrolDeviceResponse>.Failure(activated.Error!);
        await _uow.SaveChangesAsync(ct);
        var priceList = await DeviceCommandHelpers.EffectivePriceListAsync(
            _assignments, device, ct);
        return Result<EnrolDeviceResponse>.Success(new EnrolDeviceResponse(
            DeviceResponse.From(device), credential, priceList));
    }
}

public sealed record RevokeDeviceCommand(Guid DeviceId, RevokeDeviceRequest Request,
    PosActor? Actor = null) : ICommand<DeviceResponse>;

public sealed class RevokeDeviceCommandHandler
    : IRequestHandler<RevokeDeviceCommand, Result<DeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly IPosAuditLogRepository? _audit;

    public RevokeDeviceCommandHandler(IDeviceRepository devices, IUnitOfWork uow,
        TimeProvider? clock = null, IPosAuditLogRepository? audit = null)
    {
        _devices = devices; _uow = uow; _clock = clock ?? TimeProvider.System; _audit = audit;
    }

    public async Task<Result<DeviceResponse>> Handle(RevokeDeviceCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<DeviceResponse>.Failure(actor.Error!);
        var device = await _devices.GetByIdAsync(cmd.DeviceId, ct);
        if (device is null) return Result<DeviceResponse>.Failure(Errors.NotFound("Device"));
        var scope = actor.Value!.RequireStore(device.StoreId);
        if (scope.IsFailure) return Result<DeviceResponse>.Failure(scope.Error!);
        var revoked = device.Revoke(cmd.Request.Reason, _clock.GetUtcNow());
        if (revoked.IsFailure) return Result<DeviceResponse>.Failure(revoked.Error!);
        _audit?.Add(PosAuditLog.Create(device.StoreId, device.TillId, actor.Value.UserId,
            null, "DEVICE_REVOKED", "EnrolledDevice", device.Id, cmd.Request.Reason,
            $"code={device.Code}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<DeviceResponse>.Success(DeviceResponse.From(device));
    }
}

public sealed record ReissueEnrolmentCommand(Guid DeviceId, PosActor? Actor = null)
    : ICommand<CreateDeviceResponse>;

public sealed class ReissueEnrolmentCommandHandler
    : IRequestHandler<ReissueEnrolmentCommand, Result<CreateDeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IUnitOfWork _uow;
    private readonly DeviceSyncOptions _options;
    private readonly TimeProvider _clock;

    public ReissueEnrolmentCommandHandler(IDeviceRepository devices, IUnitOfWork uow,
        DeviceSyncOptions? options = null, TimeProvider? clock = null)
    {
        _devices = devices; _uow = uow;
        _options = options ?? new DeviceSyncOptions(); _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<CreateDeviceResponse>> Handle(ReissueEnrolmentCommand cmd,
        CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<CreateDeviceResponse>.Failure(actor.Error!);
        var device = await _devices.GetByIdAsync(cmd.DeviceId, ct);
        if (device is null) return Result<CreateDeviceResponse>.Failure(Errors.NotFound("Device"));
        var scope = actor.Value!.RequireStore(device.StoreId);
        if (scope.IsFailure) return Result<CreateDeviceResponse>.Failure(scope.Error!);
        var code = DeviceCredentials.GenerateEnrolmentCode();
        var expires = _clock.GetUtcNow().AddHours(_options.EnrolmentHours);
        device.ReissueEnrolment(DeviceCredentials.Hash(code), expires);
        await _uow.SaveChangesAsync(ct);
        return Result<CreateDeviceResponse>.Success(new CreateDeviceResponse(
            DeviceResponse.From(device), code, expires));
    }
}

public sealed record AssignDevicePriceListCommand(Guid DeviceId,
    AssignPriceListRequest Request, PosActor? Actor = null) : ICommand<DeviceResponse>;

public sealed class AssignDevicePriceListCommandHandler
    : IRequestHandler<AssignDevicePriceListCommand, Result<DeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IUnitOfWork _uow;
    public AssignDevicePriceListCommandHandler(IDeviceRepository devices, IUnitOfWork uow)
    { _devices = devices; _uow = uow; }

    public async Task<Result<DeviceResponse>> Handle(AssignDevicePriceListCommand cmd,
        CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<DeviceResponse>.Failure(actor.Error!);
        var device = await _devices.GetByIdAsync(cmd.DeviceId, ct);
        if (device is null) return Result<DeviceResponse>.Failure(Errors.NotFound("Device"));
        var scope = actor.Value!.RequireStore(device.StoreId);
        if (scope.IsFailure) return Result<DeviceResponse>.Failure(scope.Error!);
        device.AssignPriceList(cmd.Request.PriceListId);
        await _uow.SaveChangesAsync(ct);
        return Result<DeviceResponse>.Success(DeviceResponse.From(device));
    }
}

// ---------- Heartbeat (S-E3.1/S-E3.4) ----------
public sealed record HeartbeatCommand(Guid DeviceId, string? Credential,
    HeartbeatRequest Request) : ICommand<DeviceResponse>;

public sealed class HeartbeatCommandHandler
    : IRequestHandler<HeartbeatCommand, Result<DeviceResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    public HeartbeatCommandHandler(IDeviceRepository devices, IUnitOfWork uow,
        TimeProvider? clock = null)
    { _devices = devices; _uow = uow; _clock = clock ?? TimeProvider.System; }

    public async Task<Result<DeviceResponse>> Handle(HeartbeatCommand cmd, CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, cmd.DeviceId,
            cmd.Credential, ct);
        if (auth.IsFailure) return Result<DeviceResponse>.Failure(auth.Error!);
        var r = cmd.Request;
        auth.Value!.Heartbeat(_clock.GetUtcNow(), r.AppVersion, r.QueueDepth,
            r.OldestQueuedAt, r.QueuedValue, r.PrinterStatus, r.Capabilities,
            r.PeripheralProfile);
        await _uow.SaveChangesAsync(ct);
        return Result<DeviceResponse>.Success(DeviceResponse.From(auth.Value));
    }
}

// ---------- Assortment + store price list (S-E3.3, S-E2.11) ----------
public sealed record SetAssortmentCommand(SetAssortmentRequest Request,
    PosActor? Actor = null) : ICommand<AssortmentResponse>;

public sealed class SetAssortmentCommandValidator : AbstractValidator<SetAssortmentCommand>
{
    public SetAssortmentCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Status).NotEmpty();
        RuleFor(x => x.Request.Reason).MaximumLength(500);
    }
}

public sealed class SetAssortmentCommandHandler
    : IRequestHandler<SetAssortmentCommand, Result<AssortmentResponse>>
{
    private readonly IStoreAssortmentRepository _assortment;
    private readonly IMasterPackRepository _pack;
    private readonly IUnitOfWork _uow;

    public SetAssortmentCommandHandler(IStoreAssortmentRepository assortment,
        IMasterPackRepository pack, IUnitOfWork uow)
    { _assortment = assortment; _pack = pack; _uow = uow; }

    public async Task<Result<AssortmentResponse>> Handle(SetAssortmentCommand cmd,
        CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<AssortmentResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure) return Result<AssortmentResponse>.Failure(scope.Error!);
        var r = cmd.Request;
        var row = (await _assortment.ListAsync(
            a => a.StoreId == r.StoreId && a.SkuId == r.SkuId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (row is null)
        {
            var created = StoreAssortment.Create(r.StoreId, r.SkuId, r.Status, r.Reason);
            if (created.IsFailure) return Result<AssortmentResponse>.Failure(created.Error!);
            row = created.Value!;
            _assortment.Add(row);
        }
        else
        {
            var set = row.SetStatus(r.Status, r.Reason);
            if (set.IsFailure) return Result<AssortmentResponse>.Failure(set.Error!);
        }
        // Forced update into the pack feed: delisted = DELETE tombstone for
        // this store's tills, blocked/recalled = forced BLOCK, listed = UPSERT.
        var payload = JsonSerializer.Serialize(new
        {
            storeId = row.StoreId, skuId = row.SkuId, status = row.Status, reason = row.Reason,
        });
        var operation = row.Status switch
        {
            StoreAssortment.Delisted => MasterChange.Delete,
            StoreAssortment.Blocked or StoreAssortment.Recalled => MasterChange.Block,
            _ => MasterChange.Upsert,
        };
        await new MasterPackWriter(_pack).ApplyAsync(
            MasterPackItem.StoreScope(row.StoreId), MasterPackItem.Assortment, row.SkuId,
            row.SkuId, operation, payload, row.IsSellable, row.IsForced, null, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<AssortmentResponse>.Success(AssortmentResponse.From(row));
    }
}

public sealed record AssignStorePriceListCommand(AssignStorePriceListRequest Request,
    PosActor? Actor = null) : ICommand<StorePriceListResponse>;

public sealed class AssignStorePriceListCommandValidator
    : AbstractValidator<AssignStorePriceListCommand>
{
    public AssignStorePriceListCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.PriceListId).NotEmpty();
    }
}

public sealed class AssignStorePriceListCommandHandler
    : IRequestHandler<AssignStorePriceListCommand, Result<StorePriceListResponse>>
{
    private readonly IStorePriceListAssignmentRepository _assignments;
    private readonly IMasterPackRepository _pack;
    private readonly IUnitOfWork _uow;

    public AssignStorePriceListCommandHandler(
        IStorePriceListAssignmentRepository assignments, IMasterPackRepository pack,
        IUnitOfWork uow)
    { _assignments = assignments; _pack = pack; _uow = uow; }

    public async Task<Result<StorePriceListResponse>> Handle(
        AssignStorePriceListCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure) return Result<StorePriceListResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure) return Result<StorePriceListResponse>.Failure(scope.Error!);
        var r = cmd.Request;
        var row = (await _assignments.ListAsync(a => a.StoreId == r.StoreId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (row is null)
        {
            var created = StorePriceListAssignment.Create(r.StoreId, r.PriceListId,
                r.EffectiveFrom);
            if (created.IsFailure)
                return Result<StorePriceListResponse>.Failure(created.Error!);
            row = created.Value!;
            _assignments.Add(row);
        }
        else
        {
            row.Reassign(r.PriceListId, r.EffectiveFrom);
        }
        // Devices learn their price book changed through the same feed and
        // re-snapshot the new price-list scope.
        var payload = JsonSerializer.Serialize(new
        {
            storeId = row.StoreId, priceListId = row.PriceListId,
            effectiveFrom = row.EffectiveFrom,
        });
        await new MasterPackWriter(_pack).ApplyAsync(
            MasterPackItem.StoreScope(row.StoreId), "PRICE_LIST_ASSIGNMENT", row.StoreId,
            null, MasterChange.Upsert, payload, true, false,
            row.EffectiveFrom is { } d
                ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                : null, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<StorePriceListResponse>.Success(StorePriceListResponse.From(row));
    }
}

// ---------- Pack pull / ack (S-E3.2) ----------
public sealed record PullSnapshotCommand(Guid DeviceId, string? Credential)
    : ICommand<MasterSnapshotResponse>;

public sealed class PullSnapshotCommandHandler
    : IRequestHandler<PullSnapshotCommand, Result<MasterSnapshotResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly IMasterPackRepository _pack;

    public PullSnapshotCommandHandler(IDeviceRepository devices, IMasterPackRepository pack,
        IStorePriceListAssignmentRepository? assignments = null)
    { _devices = devices; _pack = pack; _assignments = assignments; }

    public async Task<Result<MasterSnapshotResponse>> Handle(PullSnapshotCommand cmd,
        CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, cmd.DeviceId,
            cmd.Credential, ct);
        if (auth.IsFailure) return Result<MasterSnapshotResponse>.Failure(auth.Error!);
        var device = auth.Value!;
        var priceList = await DeviceCommandHelpers.EffectivePriceListAsync(
            _assignments, device, ct);
        var scopes = MasterPackWriter.ScopesFor(device, priceList);
        var items = await _pack.SnapshotItemsAsync(scopes, ct);
        var latest = await _pack.LatestVersionAsync(ct);
        // Delisted assortment tombstones are excluded from a fresh snapshot
        // (the SKU simply is not in this till's pack); block/recall
        // tombstones stay so the till can warn on scan.
        var entries = items
            .Where(i => !(i.EntityType == MasterPackItem.Assortment && !i.IsSellable
                && !i.IsForced))
            // Slice 10 Part B: erased customers never enter a fresh
            // snapshot (existing devices get the DELETE via delta).
            .Where(i => !(i.EntityType == MasterPackItem.Customer
                && i.Payload.Contains("\"erased\":true")))
            .Select(i => new MasterPackEntry(i.PackVersion, i.ScopeKey, i.EntityType,
                i.EntityId, i.SkuId,
                i.IsForced && !i.IsSellable ? MasterChange.Block : MasterChange.Upsert,
                i.Payload, i.IsSellable, i.IsForced, null))
            .ToList();
        return Result<MasterSnapshotResponse>.Success(new MasterSnapshotResponse(
            device.Id, device.StoreId, priceList, latest,
            entries.Any(e => e.IsForced), entries));
    }
}

public sealed record PullDeltaCommand(Guid DeviceId, string? Credential,
    long SinceVersion, int Limit = 500) : ICommand<MasterDeltaResponse>;

public sealed class PullDeltaCommandHandler
    : IRequestHandler<PullDeltaCommand, Result<MasterDeltaResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly IMasterPackRepository _pack;

    public PullDeltaCommandHandler(IDeviceRepository devices, IMasterPackRepository pack,
        IStorePriceListAssignmentRepository? assignments = null)
    { _devices = devices; _pack = pack; _assignments = assignments; }

    public async Task<Result<MasterDeltaResponse>> Handle(PullDeltaCommand cmd,
        CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, cmd.DeviceId,
            cmd.Credential, ct);
        if (auth.IsFailure) return Result<MasterDeltaResponse>.Failure(auth.Error!);
        var device = auth.Value!;
        var priceList = await DeviceCommandHelpers.EffectivePriceListAsync(
            _assignments, device, ct);
        var scopes = MasterPackWriter.ScopesFor(device, priceList);
        var limit = Math.Clamp(cmd.Limit, 1, 1000);
        var changes = await _pack.ChangesSinceAsync(scopes, cmd.SinceVersion, limit + 1, ct);
        var hasMore = changes.Count > limit;
        var page = changes.Take(limit).ToList();
        var latest = await _pack.LatestVersionAsync(ct);
        var entries = page.Select(c => new MasterPackEntry(c.PackVersion, c.ScopeKey,
            c.EntityType, c.EntityId, c.SkuId, c.Operation, c.Payload,
            c.Operation == MasterChange.Upsert, c.IsForced, c.EffectiveFrom)).ToList();
        return Result<MasterDeltaResponse>.Success(new MasterDeltaResponse(
            device.Id, cmd.SinceVersion, latest,
            page.Count > 0 ? page[^1].PackVersion : cmd.SinceVersion,
            hasMore, entries.Any(e => e.IsForced), entries));
    }
}

public sealed record AckPackCommand(Guid DeviceId, string? Credential,
    AckPackRequest Request) : ICommand<AckPackResponse>;

public sealed class AckPackCommandValidator : AbstractValidator<AckPackCommand>
{
    public AckPackCommandValidator() =>
        RuleFor(x => x.Request.PackVersion).GreaterThanOrEqualTo(0);
}

public sealed class AckPackCommandHandler
    : IRequestHandler<AckPackCommand, Result<AckPackResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IMasterPackRepository _pack;
    private readonly IUnitOfWork _uow;
    private readonly DeviceSyncOptions _options;
    private readonly TimeProvider _clock;

    public AckPackCommandHandler(IDeviceRepository devices, IMasterPackRepository pack,
        IUnitOfWork uow, DeviceSyncOptions? options = null, TimeProvider? clock = null)
    {
        _devices = devices; _pack = pack; _uow = uow;
        _options = options ?? new DeviceSyncOptions(); _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<AckPackResponse>> Handle(AckPackCommand cmd, CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, cmd.DeviceId,
            cmd.Credential, ct);
        if (auth.IsFailure) return Result<AckPackResponse>.Failure(auth.Error!);
        var device = auth.Value!;
        var latest = await _pack.LatestVersionAsync(ct);
        if (cmd.Request.PackVersion > latest)
            return Result<AckPackResponse>.Failure(Errors.Validation(
                $"Cannot ack pack v{cmd.Request.PackVersion}: latest published is v{latest}."));
        var now = _clock.GetUtcNow();
        var acked = device.AckPack(cmd.Request.PackVersion, now);
        if (acked.IsFailure) return Result<AckPackResponse>.Failure(acked.Error!);
        _pack.AddAck(DeviceSyncAck.Create(device.Id, cmd.Request.PackVersion,
            cmd.Request.Checksum));
        await _uow.SaveChangesAsync(ct);
        return Result<AckPackResponse>.Success(new AckPackResponse(device.Id,
            device.AckedPackVersion, now, latest,
            DeviceCommandHelpers.IsStale(device, latest, _options, now)));
    }
}
