using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pos.Application.Queries.Ingestion;

/// <summary>Device ingestion status (S-E4.6): the till reconciles its
/// IndexedDB queue against what the server actually holds.</summary>
public sealed record IngestionStatusQuery(Guid DeviceId, string? Credential)
    : IQuery<IngestionStatusResponse>;

public sealed class IngestionStatusQueryHandler
    : IRequestHandler<IngestionStatusQuery, Result<IngestionStatusResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IOfflineIngestionRepository _ingestions;

    public IngestionStatusQueryHandler(IDeviceRepository devices,
        IOfflineIngestionRepository ingestions)
    {
        _devices = devices; _ingestions = ingestions;
    }

    public async Task<Result<IngestionStatusResponse>> Handle(
        IngestionStatusQuery query, CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, query.DeviceId,
            query.Credential, ct);
        if (auth.IsFailure)
            return Result<IngestionStatusResponse>.Failure(auth.Error!);
        var device = auth.Value!;
        var summary = (await _ingestions.SummariesAsync(
            new[] { device.Id }, ct)).FirstOrDefault();
        var rejected = await _ingestions.ListAsync(
            i => i.DeviceId == device.Id
                && i.Status == OfflineIngestion.Rejected,
            new PaginationParams(1, 100), ct);
        return Result<IngestionStatusResponse>.Success(new IngestionStatusResponse(
            device.Id, device.LastIngestedSequence, device.LastIngestedAt,
            summary?.AcceptedCount ?? 0, summary?.RejectedCount ?? 0,
            summary?.OpenConflictCount ?? 0, summary?.OldestPendingAt,
            summary?.PendingValue ?? 0m,
            rejected.Items.Select(OfflineIngestionResponse.From).ToList()));
    }
}

/// <summary>Admin ingestion ledger read (pos.read, store-scoped).</summary>
public sealed record ListIngestionsQuery(PaginationParams Paging, Guid? DeviceId,
    string? Status, PosActor? Actor = null)
    : IQuery<PagedResult<OfflineIngestionResponse>>;

public sealed class ListIngestionsQueryHandler
    : IRequestHandler<ListIngestionsQuery, Result<PagedResult<OfflineIngestionResponse>>>
{
    private readonly IOfflineIngestionRepository _ingestions;
    public ListIngestionsQueryHandler(IOfflineIngestionRepository ingestions)
        => _ingestions = ingestions;

    public async Task<Result<PagedResult<OfflineIngestionResponse>>> Handle(
        ListIngestionsQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<PagedResult<OfflineIngestionResponse>>.Failure(actor.Error!);
        var unrestricted = actor.Value!.Permissions.Contains(PosActor.StoreUnrestricted);
        var storeIds = actor.Value.StoreIds;
        var page = await _ingestions.ListAsync(
            i => (query.DeviceId == null || i.DeviceId == query.DeviceId)
                && (query.Status == null || i.Status == query.Status)
                && (unrestricted || storeIds.Contains(i.StoreId)),
            query.Paging, ct);
        return Result<PagedResult<OfflineIngestionResponse>>.Success(
            new PagedResult<OfflineIngestionResponse>(
                page.Items.Select(OfflineIngestionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

/// <summary>Offline policy for a device (S-E4.4 bounded authority).</summary>
public sealed record OfflinePolicyQuery(Guid DeviceId, string? Credential)
    : IQuery<OfflinePolicyResponse>;

public sealed class OfflinePolicyQueryHandler
    : IRequestHandler<OfflinePolicyQuery, Result<OfflinePolicyResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly OfflinePolicyOptions _policy;

    public OfflinePolicyQueryHandler(IDeviceRepository devices,
        OfflinePolicyOptions? policy = null)
    {
        _devices = devices; _policy = policy ?? new OfflinePolicyOptions();
    }

    public async Task<Result<OfflinePolicyResponse>> Handle(
        OfflinePolicyQuery query, CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, query.DeviceId,
            query.Credential, ct);
        return auth.IsFailure
            ? Result<OfflinePolicyResponse>.Failure(auth.Error!)
            : Result<OfflinePolicyResponse>.Success(_policy.ToResponse());
    }
}
