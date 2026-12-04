using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record SupplierResponse(Guid Id, string Code, string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SupplierResponse From(Supplier s) =>
        new(s.Id, s.Code, s.Name, s.Gstin, s.ContactJson, s.PaymentTerms, s.Status,
            s.CreatedAt, s.UpdatedAt, s.Version);
}

public sealed record CreateSupplierRequest(string Code, string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms);

public sealed record UpdateSupplierRequest(string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms);
