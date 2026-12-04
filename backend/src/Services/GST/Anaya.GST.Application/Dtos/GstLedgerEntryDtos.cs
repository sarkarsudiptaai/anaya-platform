using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateGstLedgerEntryRequest(Guid DocumentId, string DocumentType,
    decimal Cgst, decimal Sgst, decimal Igst, decimal ItcClaimed, string Period);

public sealed record GstLedgerEntryResponse(Guid Id, Guid DocumentId,
    string DocumentType, decimal Cgst, decimal Sgst, decimal Igst,
    decimal ItcClaimed, string Period,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static GstLedgerEntryResponse From(GstLedgerEntry e) => new(e.Id,
        e.DocumentId, e.DocumentType, e.Cgst, e.Sgst, e.Igst, e.ItcClaimed,
        e.Period, e.CreatedAt, e.UpdatedAt, e.Version);
}
