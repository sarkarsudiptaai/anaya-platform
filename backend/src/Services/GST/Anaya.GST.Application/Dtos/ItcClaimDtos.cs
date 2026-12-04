using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateItcClaimRequest(Guid SupplierInvoiceId, decimal ItcAmount);

public sealed record ItcClaimResponse(Guid Id, Guid SupplierInvoiceId,
    decimal ItcAmount, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ItcClaimResponse From(ItcClaim e) => new(e.Id, e.SupplierInvoiceId,
        e.ItcAmount, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
