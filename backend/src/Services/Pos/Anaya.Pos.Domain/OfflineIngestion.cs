using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Server-side ingestion ledger for one offline document (Slice 5, S-E4.2):
/// the atomic upload unit from an enrolled device. One row per
/// (device, client document) — a replay of the same document returns this
/// row's original outcome instead of posting twice, and a replay with a
/// different payload hash is rejected as a duplicate mismatch, never
/// silently overwritten. Status is ACCEPTED (the document posted; open
/// conflicts may still exist against it) or REJECTED (nothing posted; the
/// reason goes back to the till and the entry stays visible there until a
/// person deals with it — never silent loss). The payload is stored as
/// received so a rejected/conflicted document can be inspected and
/// exported exactly as the device sent it.
/// </summary>
public sealed class OfflineIngestion : IAuditable
{
    public const string SaleDocument = "SALE";
    public const string ReturnDocument = "RETURN";
    public const string CountDocument = "COUNT";
    public const string ReceiveDraftDocument = "RECEIVE_DRAFT";
    public const string PickConfirmDocument = "PICK_CONFIRM";
    /// <summary>Scan-to-register deduction captured offline (Slice 7,
    /// S-E6.9): queued here, posted by Inventory's consumer; oversell
    /// surfaces as an exception, never negative stock.</summary>
    public const string ScanDeductDocument = "SCAN_DEDUCT";

    public static readonly string[] DocumentTypes =
    {
        SaleDocument, ReturnDocument, CountDocument, ReceiveDraftDocument,
        PickConfirmDocument, ScanDeductDocument,
    };

    public const string Accepted = "ACCEPTED";
    public const string Rejected = "REJECTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid? TillId { get; private set; }
    public string DocumentType { get; private set; } = SaleDocument;
    /// <summary>The device's own document id (IndexedDB localId).</summary>
    public Guid ClientDocumentId { get; private set; }
    /// <summary>Per-device monotonic sequence allocated on the device.</summary>
    public long DeviceSequence { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string? InvoiceNumber { get; private set; }
    /// <summary>SHA-256 of the canonical document payload as received.</summary>
    public string PayloadHash { get; private set; } = string.Empty;
    public string Payload { get; private set; } = "{}";
    public string Status { get; private set; } = Accepted;
    public string? ReasonCode { get; private set; }
    public string? Reason { get; private set; }
    /// <summary>Server sale identity for an accepted SALE (the ack carries it).</summary>
    public Guid? ServerSaleId { get; private set; }
    /// <summary>Day session the client claimed (may be closed/unknown).</summary>
    public Guid? ClaimedDaySessionId { get; private set; }
    /// <summary>Business date the server assigned (S-E4.3) — a late offline
    /// sale never silently rewrites a closed day/Z.</summary>
    public DateOnly? BusinessDate { get; private set; }
    public DateTimeOffset ClientCreatedAt { get; private set; }
    /// <summary>Master-pack version the device sold from.</summary>
    public long? PackVersionUsed { get; private set; }
    /// <summary>Cashier who rang it: the JWT actor when present, otherwise
    /// the device-claimed id (recorded, not trusted for authorization).</summary>
    public Guid? CashierId { get; private set; }
    public decimal GrandTotal { get; private set; }
    public int ConflictCount { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset FirstReceivedAt { get; private set; }
    public DateTimeOffset LastReceivedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private OfflineIngestion() { }

    public static Result<OfflineIngestion> Create(Guid deviceId, Guid storeId,
        Guid? tillId, string documentType, Guid clientDocumentId,
        long deviceSequence, string idempotencyKey, string? invoiceNumber,
        string payloadHash, string payload, Guid? claimedDaySessionId,
        DateTimeOffset clientCreatedAt, long? packVersionUsed, Guid? cashierId,
        decimal grandTotal, DateTimeOffset now)
    {
        if (deviceId == Guid.Empty || storeId == Guid.Empty)
            return Fail("DeviceId and StoreId are required.");
        var type = (documentType ?? string.Empty).Trim().ToUpperInvariant();
        if (!DocumentTypes.Contains(type))
            return Fail($"DocumentType must be one of {string.Join(", ", DocumentTypes)}.");
        if (clientDocumentId == Guid.Empty)
            return Fail("ClientDocumentId is required.");
        if (deviceSequence <= 0)
            return Fail("DeviceSequence must be greater than zero.");
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return Fail("IdempotencyKey is required.");
        if (string.IsNullOrWhiteSpace(payloadHash) || string.IsNullOrWhiteSpace(payload))
            return Fail("Payload and its hash are required.");
        return Result<OfflineIngestion>.Success(new OfflineIngestion
        {
            Id = Guid.NewGuid(), DeviceId = deviceId, StoreId = storeId,
            TillId = tillId, DocumentType = type,
            ClientDocumentId = clientDocumentId, DeviceSequence = deviceSequence,
            IdempotencyKey = idempotencyKey.Trim(),
            InvoiceNumber = string.IsNullOrWhiteSpace(invoiceNumber)
                ? null : invoiceNumber.Trim(),
            PayloadHash = payloadHash, Payload = payload,
            ClaimedDaySessionId = claimedDaySessionId,
            ClientCreatedAt = clientCreatedAt, PackVersionUsed = packVersionUsed,
            CashierId = cashierId, GrandTotal = grandTotal,
            Attempts = 1, FirstReceivedAt = now, LastReceivedAt = now,
        });
        static Result<OfflineIngestion> Fail(string m) =>
            Result<OfflineIngestion>.Failure(Errors.Validation(m));
    }

    public void Accept(Guid? serverSaleId, DateOnly? businessDate, int conflictCount)
    {
        Status = Accepted;
        ServerSaleId = serverSaleId;
        BusinessDate = businessDate;
        ConflictCount = conflictCount;
        ReasonCode = null;
        Reason = null;
    }

    public void Reject(string reasonCode, string reason)
    {
        Status = Rejected;
        ReasonCode = reasonCode;
        Reason = reason;
    }

    /// <summary>A replay attempt against the same document: counted, and the
    /// original outcome stands (the handler decides duplicate vs mismatch).</summary>
    public void RecordAttempt(DateTimeOffset now)
    {
        Attempts++;
        LastReceivedAt = now;
    }
}
