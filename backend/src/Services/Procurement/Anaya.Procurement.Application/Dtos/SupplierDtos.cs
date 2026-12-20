using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record SupplierResponse(Guid Id, string Code, string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    int? LeadTimeDays = null, decimal? Moq = null, decimal? Rating = null,
    int? PaymentTermsDays = null)
{
    public static SupplierResponse From(Supplier s) =>
        new(s.Id, s.Code, s.Name, s.Gstin, s.ContactJson, s.PaymentTerms, s.Status,
            s.CreatedAt, s.UpdatedAt, s.Version, s.LeadTimeDays, s.Moq, s.Rating,
            s.PaymentTermsDays);
}

public sealed record CreateSupplierRequest(string Code, string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms);

public sealed record UpdateSupplierRequest(string Name, string? Gstin,
    string? ContactJson, string? PaymentTerms);
