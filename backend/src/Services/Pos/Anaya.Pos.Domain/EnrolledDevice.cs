using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// An enrolled physical device (Slice 4, S-E3.1): a till bound to one store
/// + register (till_id references identity.registers), or a handheld bound
/// to one store. Lifecycle PENDING (created by an admin, one-time enrolment
/// code issued) → ACTIVE (device presented the code, received its own
/// credential) → REVOKED (admin; takes effect immediately at day-open/sale/
/// heartbeat/sync). Only hashes of the enrolment code and the device
/// credential are stored — never plaintext, never a user password.
/// Capability/peripheral profile is free-form JSON declared by the device
/// (web-standards abstraction only; no vendor SDK claims). Heartbeat fields
/// feed the fleet health view (S-E3.4); acked pack version feeds sync
/// staleness (S-E3.2).
/// </summary>
public sealed class EnrolledDevice : IAuditable
{
    public const string Till = "TILL";
    public const string Handheld = "HANDHELD";
    public const string Pending = "PENDING";
    public const string Active = "ACTIVE";
    public const string Revoked = "REVOKED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    /// <summary>Register binding for TILL devices; null for handhelds.</summary>
    public Guid? TillId { get; private set; }
    public string DeviceType { get; private set; } = Till;
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Status { get; private set; } = Pending;
    public string? EnrolmentCodeHash { get; private set; }
    public DateTimeOffset? EnrolmentExpiresAt { get; private set; }
    public string? CredentialHash { get; private set; }
    /// <summary>Device-level price-list override; null = inherit the store
    /// assignment (S-E2.11 remainder).</summary>
    public Guid? PriceListId { get; private set; }
    public string? Capabilities { get; private set; }
    public string? PeripheralProfile { get; private set; }
    public string? AppVersion { get; private set; }
    public string? Platform { get; private set; }
    public DateTimeOffset? LastSeenAt { get; private set; }
    public long AckedPackVersion { get; private set; }
    public DateTimeOffset? AckedAt { get; private set; }
    public int QueueDepth { get; private set; }
    public DateTimeOffset? OldestQueuedAt { get; private set; }
    public decimal QueuedValue { get; private set; }
    public string? PrinterStatus { get; private set; }
    /// <summary>Highest device sequence ingested so far (S-E4.2 gap check).</summary>
    public long LastIngestedSequence { get; private set; }
    public DateTimeOffset? LastIngestedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevokeReason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private EnrolledDevice() { }

    public static Result<EnrolledDevice> Create(Guid storeId, Guid? tillId, string deviceType,
        string code, string name, string enrolmentCodeHash, DateTimeOffset enrolmentExpiresAt,
        Guid? priceListId)
    {
        if (storeId == Guid.Empty) return Fail("StoreId is required.");
        var type = (deviceType ?? string.Empty).Trim().ToUpperInvariant();
        if (type is not (Till or Handheld)) return Fail("DeviceType must be TILL or HANDHELD.");
        if (type == Till && (tillId is null || tillId == Guid.Empty))
            return Fail("A TILL device must be bound to a till/register.");
        if (string.IsNullOrWhiteSpace(code)) return Fail("Device code is required.");
        if (string.IsNullOrWhiteSpace(name)) return Fail("Device name is required.");
        if (string.IsNullOrWhiteSpace(enrolmentCodeHash)) return Fail("Enrolment code hash is required.");
        return Result<EnrolledDevice>.Success(new EnrolledDevice
        {
            Id = Guid.NewGuid(), StoreId = storeId,
            TillId = type == Till ? tillId : null, DeviceType = type,
            Code = code.Trim(), Name = name.Trim(), Status = Pending,
            EnrolmentCodeHash = enrolmentCodeHash, EnrolmentExpiresAt = enrolmentExpiresAt,
            PriceListId = priceListId,
        });
        static Result<EnrolledDevice> Fail(string m) =>
            Result<EnrolledDevice>.Failure(Errors.Validation(m));
    }

    /// <summary>PENDING → ACTIVE on presentation of the one-time code.
    /// The caller verifies the hash + expiry; the code is burned here.</summary>
    public Result Activate(string credentialHash, string? appVersion, string? platform,
        string? capabilities, string? peripheralProfile, DateTimeOffset now)
    {
        if (Status != Pending)
            return Result.Failure(Errors.Conflict($"Device is {Status}, not PENDING enrolment."));
        Status = Active;
        CredentialHash = credentialHash;
        EnrolmentCodeHash = null;
        EnrolmentExpiresAt = null;
        AppVersion = Blank(appVersion); Platform = Blank(platform);
        Capabilities = Blank(capabilities); PeripheralProfile = Blank(peripheralProfile);
        LastSeenAt = now;
        return Result.Success();
    }

    public Result Revoke(string? reason, DateTimeOffset now)
    {
        if (Status == Revoked) return Result.Failure(Errors.Conflict("Device is already REVOKED."));
        Status = Revoked; RevokedAt = now; RevokeReason = Blank(reason);
        CredentialHash = null; EnrolmentCodeHash = null;
        return Result.Success();
    }

    /// <summary>Re-issue a one-time enrolment code (lost device / re-provision).
    /// A REVOKED device returns to PENDING only through this explicit admin act.</summary>
    public void ReissueEnrolment(string codeHash, DateTimeOffset expiresAt)
    {
        Status = Pending; EnrolmentCodeHash = codeHash; EnrolmentExpiresAt = expiresAt;
        CredentialHash = null; RevokedAt = null; RevokeReason = null;
    }

    public void AssignPriceList(Guid? priceListId) => PriceListId = priceListId;

    public void Heartbeat(DateTimeOffset now, string? appVersion, int queueDepth,
        DateTimeOffset? oldestQueuedAt, decimal queuedValue, string? printerStatus,
        string? capabilities, string? peripheralProfile)
    {
        LastSeenAt = now;
        if (!string.IsNullOrWhiteSpace(appVersion)) AppVersion = appVersion.Trim();
        QueueDepth = Math.Max(0, queueDepth);
        OldestQueuedAt = queueDepth > 0 ? oldestQueuedAt : null;
        QueuedValue = Math.Max(0m, queuedValue);
        PrinterStatus = Blank(printerStatus) ?? PrinterStatus;
        Capabilities = Blank(capabilities) ?? Capabilities;
        PeripheralProfile = Blank(peripheralProfile) ?? PeripheralProfile;
    }

    /// <summary>Ack is monotonic: a device can never ack backwards.</summary>
    public Result AckPack(long packVersion, DateTimeOffset now)
    {
        if (packVersion < AckedPackVersion)
            return Result.Failure(Errors.Validation(
                $"Pack ack cannot go backwards (acked {AckedPackVersion}, got {packVersion})."));
        AckedPackVersion = packVersion; AckedAt = now; LastSeenAt = now;
        return Result.Success();
    }

    /// <summary>Records an ingested document (S-E4.2): sequence only moves
    /// forward; a late out-of-order document does not rewind it.</summary>
    public void RecordIngestion(long deviceSequence, DateTimeOffset now)
    {
        if (deviceSequence > LastIngestedSequence)
            LastIngestedSequence = deviceSequence;
        LastIngestedAt = now;
        LastSeenAt = now;
    }

    public bool IsUsableFor(Guid storeId, Guid tillId) =>
        Status == Active && DeviceType == Till && StoreId == storeId && TillId == tillId;

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
