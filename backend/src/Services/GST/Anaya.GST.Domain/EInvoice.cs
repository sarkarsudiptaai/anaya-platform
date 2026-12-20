using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One e-invoice record. The invoice itself lives in the sales service
/// (InvoiceId is a plain uuid, no FK across services). This service
/// records the document and its status — it does NOT call any government
/// portal: e-invoice generation against the portal is an external
/// integration, and Babi's standing decision is placeholders only
/// (interfaces + config, no live vendor calls). The IRN, when present, is
/// unique per tenant. Once issued, an e-invoice is never edited; a
/// cancellation is a status transition, never a delete.
/// </summary>
public sealed class EInvoice : IAuditable
{
    public const string Generated = "GENERATED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; private set; }
    public string? Irn { get; private set; }
    public string? AckNumber { get; private set; }
    public DateTimeOffset? AckDate { get; private set; }
    public string Status { get; private set; } = Generated;
    // Slice 12 placeholder provider seam: NOT_CONFIGURED until a vendor is
    // frozen; queue/retry/cancel-window fields only, no portal behaviour.
    public const string ProviderNotConfigured = "NOT_CONFIGURED";
    public const string ProviderQueued = "QUEUED";
    public const string ProviderIssued = "ISSUED";
    public const string ProviderFailed = "FAILED";
    public string ProviderStatus { get; private set; } = ProviderNotConfigured;
    public int RetryCount { get; private set; }
    public DateTimeOffset? CancelDeadline { get; private set; }
    public string? PayloadJson { get; private set; }
    public string? ProviderError { get; private set; }
    public void SetProvider(string status, string? payloadJson, string? error,
        DateTimeOffset? cancelDeadline)
    {
        ProviderStatus = status; PayloadJson = payloadJson;
        ProviderError = error; CancelDeadline = cancelDeadline;
    }
    public void RecordRetry() => RetryCount++;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private EInvoice()
    {
    }

    private EInvoice(Guid invoiceId, string? irn, string? ackNumber,
        DateTimeOffset? ackDate)
    {
        Id = Guid.NewGuid();
        InvoiceId = invoiceId;
        Irn = irn;
        AckNumber = ackNumber;
        AckDate = ackDate;
    }

    public static Result<EInvoice> Create(Guid invoiceId, string? irn,
        string? ackNumber, DateTimeOffset? ackDate)
    {
        if (invoiceId == Guid.Empty)
        {
            return Result<EInvoice>.Failure(Errors.Validation("InvoiceId is required."));
        }

        return Result<EInvoice>.Success(new EInvoice(invoiceId,
            string.IsNullOrWhiteSpace(irn) ? null : irn.Trim(),
            string.IsNullOrWhiteSpace(ackNumber) ? null : ackNumber.Trim(),
            ackDate));
    }

    /// <summary>Cancels an issued e-invoice. A cancelled e-invoice stays cancelled.</summary>
    public Result Cancel()
    {
        if (Status != Generated)
        {
            return Result.Failure(Errors.Validation(
                "Only a GENERATED e-invoice can be cancelled."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
