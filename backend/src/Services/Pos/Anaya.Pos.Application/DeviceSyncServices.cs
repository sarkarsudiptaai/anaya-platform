using System.Security.Cryptography;
using System.Text;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application;

/// <summary>Sync policy knobs (config Pos:*). Defaults adopted Slice 4,
/// reversible: enrolment code lives 72h; a till with un-acked changes whose
/// last ack is older than 24h is flagged stale; heartbeat within 5 minutes
/// counts as online.</summary>
public sealed record DeviceSyncOptions(double EnrolmentHours = 72, double StaleHours = 24,
    double OnlineMinutes = 5);

/// <summary>Device secrets: generated with a CSPRNG, shown once, stored only
/// as SHA-256 hashes (no passwords in the DB, standing rule). Comparison is
/// fixed-time over the hashes.</summary>
public static class DeviceCredentials
{
    public static string GenerateEnrolmentCode() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(8)); // 16 hex chars, typeable

    public static string GenerateCredential() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret.Trim())));

    public static bool Matches(string? presented, string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(presented) || string.IsNullOrWhiteSpace(storedHash))
            return false;
        var presentedHash = Encoding.UTF8.GetBytes(Hash(presented));
        var stored = Encoding.UTF8.GetBytes(storedHash);
        return presentedHash.Length == stored.Length
            && CryptographicOperations.FixedTimeEquals(presentedHash, stored);
    }
}

/// <summary>
/// Device enforcement at day-open / sale (S-E3.1): an ACTIVE TILL device
/// bound to exactly this store+till must exist. An invented, pending or
/// revoked till is blocked. The repository is optional only so pre-Slice-4
/// unit constructions keep compiling; production DI always supplies it and
/// enforcement is then unconditional.
/// </summary>
public static class DeviceGuard
{
    public static async Task<Result> RequireActiveTillAsync(IDeviceRepository? devices,
        Guid storeId, Guid tillId, CancellationToken ct)
    {
        if (devices is null) return Result.Success();
        var found = await devices.ListAsync(d => d.StoreId == storeId && d.TillId == tillId
            && d.DeviceType == EnrolledDevice.Till && d.Status == EnrolledDevice.Active,
            new PaginationParams(1, 1), ct);
        return found.Total > 0
            ? Result.Success()
            : Result.Failure(Errors.Forbidden(
                "This till is not an enrolled ACTIVE device for this store. " +
                "Enrol the device (or check it was not revoked) before opening the day or selling."));
    }

    /// <summary>Authenticate a device by its credential (heartbeat / sync /
    /// ack). Revoked or pending devices fail closed.</summary>
    public static async Task<Result<EnrolledDevice>> AuthenticateAsync(
        IDeviceRepository devices, Guid deviceId, string? credential, CancellationToken ct)
    {
        var device = await devices.GetByIdAsync(deviceId, ct);
        if (device is null) return Result<EnrolledDevice>.Failure(Errors.NotFound("Device"));
        if (device.Status != EnrolledDevice.Active
            || !DeviceCredentials.Matches(credential, device.CredentialHash))
        {
            return Result<EnrolledDevice>.Failure(Errors.Unauthorized(
                "Device credential is missing, wrong, or the device is not ACTIVE."));
        }
        return Result<EnrolledDevice>.Success(device);
    }
}

/// <summary>
/// Sellability at line-add (S-E3.3): a BLOCKED/RECALLED/DELISTED assortment
/// row blocks the line online immediately; a store that maintains an
/// assortment sells only LISTED SKUs; a pack tombstone (deactivated SKU)
/// blocks even without an assortment row. Optional repositories follow the
/// DeviceGuard convention (production always supplies them).
/// </summary>
public static class SellabilityChecker
{
    public static async Task<Result> CheckAsync(IStoreAssortmentRepository? assortment,
        IMasterPackRepository? pack, Guid storeId, Guid skuId, CancellationToken ct)
    {
        if (assortment is not null)
        {
            var row = (await assortment.ListAsync(
                a => a.StoreId == storeId && a.SkuId == skuId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (row is not null && !row.IsSellable)
            {
                return Result.Failure(Errors.Validation(
                    $"SKU is {row.Status} at this store and cannot be sold." +
                    (row.Reason is null ? string.Empty : $" Reason: {row.Reason}")));
            }
            if (row is null)
            {
                var any = await assortment.ListAsync(a => a.StoreId == storeId,
                    new PaginationParams(1, 1), ct);
                if (any.Total > 0)
                {
                    return Result.Failure(Errors.Validation(
                        "SKU is not listed in this store's assortment and cannot be sold here."));
                }
            }
        }
        if (pack is not null)
        {
            var item = await pack.GetSkuItemAsync(skuId, ct);
            if (item is not null && !item.IsSellable)
            {
                return Result.Failure(Errors.Validation(
                    "SKU is deactivated/blocked in the master pack and cannot be sold."));
            }
        }
        return Result.Success();
    }
}

/// <summary>
/// Writes one master change: appends to the versioned feed and upserts the
/// current projection in the same unit of work (S-E3.2/S-E3.5). Caller
/// saves; after save the DB identity version is stamped back onto the
/// projection row when a unit of work is supplied for the second save.
/// </summary>
public sealed class MasterPackWriter
{
    private readonly IMasterPackRepository _pack;
    public MasterPackWriter(IMasterPackRepository pack) => _pack = pack;

    public async Task<MasterChange> ApplyAsync(string scopeKey, string entityType,
        Guid entityId, Guid? skuId, string operation, string payload, bool isSellable,
        bool isForced, DateTimeOffset? effectiveFrom, CancellationToken ct)
    {
        var change = MasterChange.Create(scopeKey, entityType, entityId, skuId, operation,
            payload, isForced, effectiveFrom);
        _pack.AddChange(change);
        var item = await _pack.GetItemAsync(scopeKey, entityType, entityId, ct);
        if (item is null)
        {
            _pack.AddItem(MasterPackItem.Create(scopeKey, entityType, entityId, skuId,
                payload, isSellable, isForced));
        }
        else
        {
            item.Apply(payload, isSellable, isForced, change.PackVersion);
        }
        return change;
    }

    /// <summary>Scopes a device syncs: central masters + its store + its
    /// effective price list. Server → store → device in one feed.</summary>
    public static IReadOnlyList<string> ScopesFor(EnrolledDevice device,
        Guid? effectivePriceListId)
    {
        var scopes = new List<string> { "ALL", MasterPackItem.StoreScope(device.StoreId) };
        if (effectivePriceListId is { } pl) scopes.Add(MasterPackItem.PriceListScope(pl));
        return scopes;
    }
}
