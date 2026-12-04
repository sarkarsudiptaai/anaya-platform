using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record SupplierInvoiceResponse(Guid Id, string InvoiceNumber, Guid SupplierId,
    Guid? PoId, DateOnly InvoiceDate, decimal Amount, decimal TaxAmount, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SupplierInvoiceResponse From(SupplierInvoice i) =>
        new(i.Id, i.InvoiceNumber, i.SupplierId, i.PoId, i.InvoiceDate, i.Amount,
            i.TaxAmount, i.Status, i.CreatedAt, i.UpdatedAt, i.Version);
}

public sealed record CreateSupplierInvoiceRequest(string InvoiceNumber, Guid SupplierId,
    Guid? PoId, DateOnly InvoiceDate, decimal Amount, decimal TaxAmount);

public sealed record MatchSupplierInvoiceRequest(Guid GrnId);

public sealed record ThreeWayMatchResponse(Guid Id, Guid PoId, Guid GrnId, Guid InvoiceId,
    string Status, decimal VarianceAmount, Guid? ResolvedBy,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ThreeWayMatchResponse From(ThreeWayMatch m) =>
        new(m.Id, m.PoId, m.GrnId, m.InvoiceId, m.Status, m.VarianceAmount,
            m.ResolvedBy, m.CreatedAt, m.UpdatedAt, m.Version);
}
