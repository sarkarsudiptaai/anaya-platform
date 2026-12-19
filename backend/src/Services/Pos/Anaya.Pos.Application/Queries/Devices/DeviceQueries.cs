using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pos.Application.Queries.Devices;

/// <summary>Device + fleet + assortment reads (S-E3.1, S-E3.4, S-E3.3).
/// Store-scoped actors only see their stores.</summary>
public sealed record ListDevicesQuery(PaginationParams Paging, Guid? StoreId,
    string? Status, PosActor? Actor = null) : IQuery<PagedResult<DeviceResponse>>;

public sealed class ListDevicesQueryHandler
    : IRequestHandler<ListDevicesQuery, Result<PagedResult<DeviceResponse>>>
{
    private readonly IDeviceRepository _devices;
    public ListDevicesQueryHandler(IDeviceRepository devices) => _devices = devices;

    public async Task<Result<PagedResult<DeviceResponse>>> Handle(ListDevicesQuery query,
        CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure) return Result<PagedResult<DeviceResponse>>.Failure(actor.Error!);
        if (query.StoreId is { } storeId)
        {
            var scope = actor.Value!.RequireStore(storeId);
            if (scope.IsFailure) return Result<PagedResult<DeviceResponse>>.Failure(scope.Error!);
        }
        var unrestricted = actor.Value!.Permissions.Contains(PosActor.StoreUnrestricted);
        var storeIds = actor.Value.StoreIds;
        var page = await _devices.ListAsync(
            d => (query.StoreId == null || d.StoreId == query.StoreId)
                && (query.Status == null || d.Status == query.Status)
                && (unrestricted || storeIds.Contains(d.StoreId)),
            query.Paging, ct);
        return Result<PagedResult<DeviceResponse>>.Success(new PagedResult<DeviceResponse>(
            page.Items.Select(DeviceResponse.From).ToList(), page.Page, page.PageSize,
            page.Total));
    }
}

/// <summary>Fleet health (S-E3.4): per device — online, sync lag + stale
/// flag, queue depth/age/value (heartbeat-reported), acked price-book
/// version vs latest, last closed day (Z) for tills, printer status.
/// Queue figures: ingestion state is the real depth/age/value (S-E4.6);
/// device-reported heartbeat figures remain for not-yet-uploaded docs.</summary>
public sealed record FleetHealthQuery(Guid? StoreId, PosActor? Actor = null)
    : IQuery<IReadOnlyList<DeviceHealthResponse>>;

public sealed class FleetHealthQueryHandler
    : IRequestHandler<FleetHealthQuery, Result<IReadOnlyList<DeviceHealthResponse>>>
{
    private readonly IDeviceRepository _devices;
    private readonly IMasterPackRepository _pack;
    private readonly IDaySessionRepository? _sessions;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly IOfflineIngestionRepository? _ingestions;
    private readonly DeviceSyncOptions _options;
    private readonly TimeProvider _clock;

    public FleetHealthQueryHandler(IDeviceRepository devices, IMasterPackRepository pack,
        IDaySessionRepository? sessions = null,
        IStorePriceListAssignmentRepository? assignments = null,
        DeviceSyncOptions? options = null, TimeProvider? clock = null,
        IOfflineIngestionRepository? ingestions = null)
    {
        _devices = devices; _pack = pack; _sessions = sessions;
        _assignments = assignments; _ingestions = ingestions;
        _options = options ?? new DeviceSyncOptions(); _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<IReadOnlyList<DeviceHealthResponse>>> Handle(
        FleetHealthQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<IReadOnlyList<DeviceHealthResponse>>.Failure(actor.Error!);
        if (query.StoreId is { } storeId)
        {
            var scope = actor.Value!.RequireStore(storeId);
            if (scope.IsFailure)
                return Result<IReadOnlyList<DeviceHealthResponse>>.Failure(scope.Error!);
        }
        var unrestricted = actor.Value!.Permissions.Contains(PosActor.StoreUnrestricted);
        var storeIds = actor.Value.StoreIds;
        var devices = new List<EnrolledDevice>();
        for (var page = 1; ; page++)
        {
            var batch = await _devices.ListAsync(
                d => (query.StoreId == null || d.StoreId == query.StoreId)
                    && (unrestricted || storeIds.Contains(d.StoreId)),
                new PaginationParams(page, 100), ct);
            devices.AddRange(batch.Items);
            if (devices.Count >= batch.Total || batch.Items.Count == 0) break;
        }
        var summaries = _ingestions is null
            ? new Dictionary<Guid, IngestionDeviceSummary>()
            : (await _ingestions.SummariesAsync(devices.Select(d => d.Id).ToList(), ct))
                .ToDictionary(x => x.DeviceId);
        var latest = await _pack.LatestVersionAsync(ct);
        var now = _clock.GetUtcNow();
        var rows = new List<DeviceHealthResponse>();
        foreach (var device in devices)
        {
            DateTimeOffset? lastZ = null;
            if (_sessions is not null && device.TillId is { } tillId)
            {
                var closed = await _sessions.ListAsync(
                    s => s.TillId == tillId && s.Status == DaySession.Closed,
                    new PaginationParams(1, 100), ct);
                lastZ = closed.Items.Max(s => s.ClosedAt);
            }
            var priceList = await DeviceCommandHelpers.EffectivePriceListAsync(
                _assignments, device, ct);
            summaries.TryGetValue(device.Id, out var summary);
            rows.Add(new DeviceHealthResponse(DeviceResponse.From(device),
                device.LastSeenAt is { } seen
                    && seen > now.AddMinutes(-_options.OnlineMinutes),
                latest, Math.Max(0, latest - device.AckedPackVersion),
                DeviceCommandHelpers.IsStale(device, latest, _options, now),
                lastZ, priceList,
                summary?.RejectedCount ?? 0, summary?.OpenConflictCount ?? 0,
                summary?.OldestPendingAt, summary?.PendingValue ?? 0m));
        }
        return Result<IReadOnlyList<DeviceHealthResponse>>.Success(rows);
    }
}

public sealed record ListAssortmentQuery(PaginationParams Paging, Guid StoreId,
    string? Status, PosActor? Actor = null) : IQuery<PagedResult<AssortmentResponse>>;

public sealed class ListAssortmentQueryHandler
    : IRequestHandler<ListAssortmentQuery, Result<PagedResult<AssortmentResponse>>>
{
    private readonly IStoreAssortmentRepository _assortment;
    public ListAssortmentQueryHandler(IStoreAssortmentRepository assortment)
        => _assortment = assortment;

    public async Task<Result<PagedResult<AssortmentResponse>>> Handle(
        ListAssortmentQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<PagedResult<AssortmentResponse>>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(query.StoreId);
        if (scope.IsFailure)
            return Result<PagedResult<AssortmentResponse>>.Failure(scope.Error!);
        var page = await _assortment.ListAsync(
            a => a.StoreId == query.StoreId
                && (query.Status == null || a.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<AssortmentResponse>>.Success(
            new PagedResult<AssortmentResponse>(
                page.Items.Select(AssortmentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

public sealed record GetStorePriceListQuery(Guid StoreId, PosActor? Actor = null)
    : IQuery<StorePriceListResponse>;

public sealed class GetStorePriceListQueryHandler
    : IRequestHandler<GetStorePriceListQuery, Result<StorePriceListResponse>>
{
    private readonly IStorePriceListAssignmentRepository _assignments;
    public GetStorePriceListQueryHandler(IStorePriceListAssignmentRepository assignments)
        => _assignments = assignments;

    public async Task<Result<StorePriceListResponse>> Handle(GetStorePriceListQuery query,
        CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure) return Result<StorePriceListResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(query.StoreId);
        if (scope.IsFailure) return Result<StorePriceListResponse>.Failure(scope.Error!);
        var row = (await _assignments.ListAsync(a => a.StoreId == query.StoreId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        return row is null
            ? Result<StorePriceListResponse>.Failure(
                Errors.NotFound("Store price-list assignment"))
            : Result<StorePriceListResponse>.Success(StorePriceListResponse.From(row));
    }
}
