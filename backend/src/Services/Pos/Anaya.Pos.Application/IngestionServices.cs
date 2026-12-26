using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Anaya.Pos.Application;

/// <summary>
/// Bounded offline authority + ingestion policy knobs (config Pos:Offline*).
/// Defaults adopted Slice 5, reversible: one offline sale up to ₹1,00,000,
/// queued value up to ₹5,00,000 / 500 documents, pack warns at 24h and
/// blocks at 7 days without a manager override, offline returns capped at
/// ₹5,000, a sale up to 72h late still lands on its business date (as a
/// late conflict, never rewriting a closed Z), clock skew beyond 15
/// minutes is a conflict. These bound the damage of a stale till; they do
/// not invent prices, stock or vendor behaviour.
/// </summary>
public sealed record OfflinePolicyOptions(
    decimal MaxSaleValue = 100000m,
    decimal MaxQueuedValue = 500000m,
    int MaxQueuedCount = 500,
    double PackWarnAgeHours = 24,
    double PackBlockAgeHours = 168,
    decimal OfflineReturnCap = 5000m,
    double LateAcceptHours = 72,
    double ClockSkewMinutes = 15,
    string? MinimumClientVersion = null)
{
    public OfflinePolicyResponse ToResponse() => new(MaxSaleValue, MaxQueuedValue,
        MaxQueuedCount, PackWarnAgeHours, PackBlockAgeHours, OfflineReturnCap,
        LateAcceptHours, ClockSkewMinutes, MinimumClientVersion);
}

/// <summary>Canonical payload hash for duplicate detection beyond the
/// idempotency key (S-E4.2): the same client document re-uploaded with
/// different content hashes differently and is rejected, not overwritten.</summary>
public static class IngestionPayload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(IngestDocumentRequest document) =>
        JsonSerializer.Serialize(document, Json);

    public static string Hash(IngestDocumentRequest document) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(document))));
}
