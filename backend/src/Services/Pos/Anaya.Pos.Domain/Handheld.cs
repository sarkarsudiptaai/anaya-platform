using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// One handheld work assignment (Slice 7, S-E6.8): receive / count / pick /
/// dispatch / price-check / label work assigned to an enrolled HANDHELD
/// device and/or an operator, so a shared device still attributes every
/// action. Lifecycle OPEN → CLAIMED → COMPLETED | CANCELLED. The reference
/// names the owning document (PO id, pick id, transfer id, count id) —
/// POS owns the assignment, never the stock quantity. Progress counts are
/// reported by the device as it scans; completion is the operator's
/// explicit act, and the stock effect itself posts through the owning
/// service (GRN / cycle count / pick / transfer / scan-deduct leg).
/// </summary>
public sealed class HandheldTask : IAuditable
{
    public const string Receive = "RECEIVE";
    public const string Count = "COUNT";
    public const string Pick = "PICK";
    public const string Dispatch = "DISPATCH";
    public const string PriceCheck = "PRICE_CHECK";
    public const string Label = "LABEL";
    public static readonly string[] TaskTypes =
        { Receive, Count, Pick, Dispatch, PriceCheck, Label };

    public const string Open = "OPEN";
    public const string Claimed = "CLAIMED";
    public const string Completed = "COMPLETED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    /// <summary>Enrolled HANDHELD device assigned, when device-bound.</summary>
    public Guid? DeviceId { get; private set; }
    /// <summary>Operator (JWT user) assigned / who claimed it.</summary>
    public Guid? OperatorId { get; private set; }
    public string TaskType { get; private set; } = Receive;
    public string Title { get; private set; } = string.Empty;
    /// <summary>Owning document reference (PO/pick/transfer/count id or code).</summary>
    public string? Reference { get; private set; }
    public string Status { get; private set; } = Open;
    public int ExpectedLines { get; private set; }
    public int ScannedLines { get; private set; }
    public decimal ScannedQty { get; private set; }
    public string? Note { get; private set; }
    public DateTimeOffset? ClaimedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private HandheldTask() { }

    public static Result<HandheldTask> Create(Guid storeId, Guid? deviceId,
        Guid? operatorId, string taskType, string title, string? reference,
        int expectedLines)
    {
        if (storeId == Guid.Empty) return Fail("StoreId is required.");
        var type = (taskType ?? string.Empty).Trim().ToUpperInvariant();
        if (!TaskTypes.Contains(type))
            return Fail($"TaskType must be one of {string.Join(", ", TaskTypes)}.");
        if (string.IsNullOrWhiteSpace(title)) return Fail("Title is required.");
        if (expectedLines < 0) return Fail("ExpectedLines cannot be negative.");
        return Result<HandheldTask>.Success(new HandheldTask
        {
            Id = Guid.NewGuid(), StoreId = storeId, DeviceId = deviceId,
            OperatorId = operatorId, TaskType = type, Title = title.Trim(),
            Reference = Blank(reference), ExpectedLines = expectedLines,
        });
        static Result<HandheldTask> Fail(string m) =>
            Result<HandheldTask>.Failure(Errors.Validation(m));
    }

    /// <summary>Claim binds the task to the claiming operator (shared-device
    /// attribution, S-E6.8). A task claimed by someone else cannot be
    /// silently taken — a manager reassigns by cancelling + recreating.</summary>
    public Result Claim(Guid operatorId, Guid? deviceId, DateTimeOffset now)
    {
        if (operatorId == Guid.Empty)
            return Result.Failure(Errors.Validation("OperatorId is required."));
        if (Status == Claimed && OperatorId != operatorId)
            return Result.Failure(Errors.Conflict(
                "This task is already claimed by another operator."));
        if (Status is Completed or Cancelled)
            return Result.Failure(Errors.Conflict(
                $"A {Status} task cannot be claimed."));
        Status = Claimed;
        OperatorId = operatorId;
        if (deviceId is { } d && d != Guid.Empty) DeviceId = d;
        ClaimedAt ??= now;
        return Result.Success();
    }

    /// <summary>Device-reported scan progress (monotonic — a stale report
    /// never rewinds the count).</summary>
    public Result ReportProgress(int scannedLines, decimal scannedQty)
    {
        if (Status is Completed or Cancelled)
            return Result.Failure(Errors.Conflict(
                $"A {Status} task takes no progress."));
        if (scannedLines < 0 || scannedQty < 0)
            return Result.Failure(Errors.Validation(
                "Progress cannot be negative."));
        ScannedLines = Math.Max(ScannedLines, scannedLines);
        ScannedQty = Math.Max(ScannedQty, scannedQty);
        if (Status == Open) Status = Claimed;
        return Result.Success();
    }

    public Result Complete(Guid operatorId, string? note, DateTimeOffset now)
    {
        if (Status is Completed or Cancelled)
            return Result.Failure(Errors.Conflict(
                $"A {Status} task cannot be completed."));
        Status = Completed;
        OperatorId = operatorId == Guid.Empty ? OperatorId : operatorId;
        Note = Blank(note) ?? Note;
        CompletedAt = now;
        return Result.Success();
    }

    /// <summary>Slice A: release a claimed task back to OPEN (operator
    /// shift end / wrong claim) without cancelling the work. Only the
    /// claiming operator or a manager (caller-checked) releases; progress
    /// counts stay so the next operator resumes, not restarts.</summary>
    public Result Release(Guid operatorId, bool isManager, string? note)
    {
        if (Status != Claimed)
            return Result.Failure(Errors.Conflict(
                $"Only a CLAIMED task can be released (current status: {Status})."));
        if (!isManager && OperatorId is not null && OperatorId != operatorId)
            return Result.Failure(Errors.Conflict(
                "This task is claimed by another operator; a manager must release it."));
        Status = Open;
        OperatorId = null;
        ClaimedAt = null;
        Note = Blank(note) ?? Note;
        return Result.Success();
    }

    public Result Cancel(string? note)
    {
        if (Status is Completed or Cancelled)
            return Result.Failure(Errors.Conflict(
                $"A {Status} task cannot be cancelled."));
        Status = Cancelled;
        Note = Blank(note) ?? Note;
        return Result.Success();
    }

    private static string? Blank(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>
/// One queued label print (Slice 7, S-E6.7): shelf-edge / batch / GRN /
/// carton / shipping labels queue here with their full payload, so a
/// printer jam never loses the label — reprint creates a linked job and
/// the original stays as evidence. The printer itself is a placeholder
/// abstraction (web standards only: browser print, Bluetooth HID/SPP
/// where the platform allows, ZPL/ESC-POS payload text carried for a
/// future vendor freeze — no invented vendor SDK). A job is PRINTED only
/// when a device/operator confirms it; QUEUED is the honest default.
/// </summary>
public sealed class LabelPrintJob : IAuditable
{
    public const string ShelfEdge = "SHELF_EDGE";
    public const string Batch = "BATCH";
    public const string Grn = "GRN";
    public const string Carton = "CARTON";
    public const string Shipping = "SHIPPING";
    public static readonly string[] Templates =
        { ShelfEdge, Batch, Grn, Carton, Shipping };

    public const string Queued = "QUEUED";
    public const string Printed = "PRINTED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public Guid? DeviceId { get; private set; }
    public string Template { get; private set; } = ShelfEdge;
    /// <summary>Label content as JSON (sku, name, barcode, price, batch…).</summary>
    public string Payload { get; private set; } = "{}";
    /// <summary>Rendered ZPL/ESC-POS text when the caller supplies it
    /// (placeholder printer seam — carried, never sent to a vendor).</summary>
    public string? RenderedPayload { get; private set; }
    public int Copies { get; private set; } = 1;
    public string Status { get; private set; } = Queued;
    public string? FailureReason { get; private set; }
    /// <summary>Set on a reprint: the job this one reprints.</summary>
    public Guid? ReprintOfJobId { get; private set; }
    public Guid? RequestedBy { get; private set; }
    public DateTimeOffset? PrintedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private LabelPrintJob() { }

    public static Result<LabelPrintJob> Create(Guid storeId, Guid? deviceId,
        string template, string payload, string? renderedPayload, int copies,
        Guid? requestedBy, Guid? reprintOfJobId = null)
    {
        if (storeId == Guid.Empty) return Fail("StoreId is required.");
        var kind = (template ?? string.Empty).Trim().ToUpperInvariant();
        if (!Templates.Contains(kind))
            return Fail($"Template must be one of {string.Join(", ", Templates)}.");
        if (string.IsNullOrWhiteSpace(payload)) return Fail("Payload is required.");
        if (copies is < 1 or > 100)
            return Fail("Copies must be between 1 and 100.");
        return Result<LabelPrintJob>.Success(new LabelPrintJob
        {
            Id = Guid.NewGuid(), StoreId = storeId, DeviceId = deviceId,
            Template = kind, Payload = payload.Trim(),
            RenderedPayload = Blank(renderedPayload), Copies = copies,
            RequestedBy = requestedBy, ReprintOfJobId = reprintOfJobId,
        });
        static Result<LabelPrintJob> Fail(string m) =>
            Result<LabelPrintJob>.Failure(Errors.Validation(m));
    }

    public Result MarkPrinted(DateTimeOffset now)
    {
        if (Status == Printed)
            return Result.Failure(Errors.Conflict(
                "This label job is already PRINTED; reprint it instead."));
        Status = Printed;
        PrintedAt = now;
        FailureReason = null;
        return Result.Success();
    }

    public Result MarkFailed(string? reason)
    {
        if (Status == Printed)
            return Result.Failure(Errors.Conflict(
                "A PRINTED label job cannot fail after the fact."));
        Status = Failed;
        FailureReason = Blank(reason) ?? "Printer reported a failure.";
        return Result.Success();
    }

    private static string? Blank(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
