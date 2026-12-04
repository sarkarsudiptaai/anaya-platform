using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateEInvoiceRequest(Guid InvoiceId, string? Irn,
    string? AckNumber, DateTimeOffset? AckDate);

public sealed record EInvoiceResponse(Guid Id, Guid InvoiceId, string? Irn,
    string? AckNumber, DateTimeOffset? AckDate, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static EInvoiceResponse From(EInvoice e) => new(e.Id, e.InvoiceId,
        e.Irn, e.AckNumber, e.AckDate, e.Status, e.CreatedAt, e.UpdatedAt,
        e.Version);
}
