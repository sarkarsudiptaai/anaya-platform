using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

// ---- Handheld tasks + label queue + price check (Slice 7, S-E6.6–S-E6.8) ----

public sealed record CreateHandheldTaskRequest(Guid StoreId, Guid? DeviceId,
    Guid? OperatorId, string TaskType, string Title, string? Reference = null,
    int ExpectedLines = 0);

public sealed record HandheldTaskResponse(Guid Id, Guid StoreId, Guid? DeviceId,
    Guid? OperatorId, string TaskType, string Title, string? Reference,
    string Status, int ExpectedLines, int ScannedLines, decimal ScannedQty,
    string? Note, DateTimeOffset? ClaimedAt, DateTimeOffset? CompletedAt,
    DateTimeOffset CreatedAt, int Version)
{
    public static HandheldTaskResponse From(HandheldTask t) => new(t.Id,
        t.StoreId, t.DeviceId, t.OperatorId, t.TaskType, t.Title, t.Reference,
        t.Status, t.ExpectedLines, t.ScannedLines, t.ScannedQty, t.Note,
        t.ClaimedAt, t.CompletedAt, t.CreatedAt, t.Version);
}

public sealed record ClaimHandheldTaskRequest(Guid? DeviceId = null);
public sealed record HandheldProgressRequest(int ScannedLines, decimal ScannedQty);
public sealed record CompleteHandheldTaskRequest(string? Note = null);

public sealed record CreateLabelPrintJobRequest(Guid StoreId, Guid? DeviceId,
    string Template, string Payload, string? RenderedPayload = null,
    int Copies = 1);

public sealed record LabelPrintJobResponse(Guid Id, Guid StoreId, Guid? DeviceId,
    string Template, string Payload, string? RenderedPayload, int Copies,
    string Status, string? FailureReason, Guid? ReprintOfJobId,
    Guid? RequestedBy, DateTimeOffset? PrintedAt, DateTimeOffset CreatedAt,
    int Version)
{
    public static LabelPrintJobResponse From(LabelPrintJob j) => new(j.Id,
        j.StoreId, j.DeviceId, j.Template, j.Payload, j.RenderedPayload,
        j.Copies, j.Status, j.FailureReason, j.ReprintOfJobId, j.RequestedBy,
        j.PrintedAt, j.CreatedAt, j.Version);
}

public sealed record FailLabelPrintJobRequest(string? Reason = null);

/// <summary>Scan price-check answer (S-E6.6): price/offer/sellability from
/// the master pack for this store — it never starts a sale. Stock here /
/// nearby is read by the client from Inventory (the pack stock producer
/// is still reserved, S-E3.2 partial), so this response names its source
/// honestly instead of inventing a quantity.</summary>
public sealed record PriceCheckResponse(Guid SkuId, Guid StoreId,
    string? SkuCode, string? Name, string? Barcode, string? HsnCode,
    decimal? Mrp, decimal? SellingPrice, Guid? PriceListId,
    string Sellability, long PackVersion, string PriceSource);
