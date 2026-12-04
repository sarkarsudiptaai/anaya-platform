using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateB2bCustomerRequest(string Code, string LegalName, string? Gstin,
    decimal CreditLimit, string? PaymentTerms);

public sealed record UpdateB2bCustomerRequest(string LegalName, string? Gstin,
    decimal CreditLimit, string? PaymentTerms);

public sealed record B2bCustomerResponse(Guid Id, string Code, string LegalName,
    string? Gstin, decimal CreditLimit, decimal CreditUsed, string? PaymentTerms,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static B2bCustomerResponse From(B2bCustomer e) => new(e.Id, e.Code, e.LegalName,
        e.Gstin, e.CreditLimit, e.CreditUsed, e.PaymentTerms, e.Status, e.CreatedAt,
        e.UpdatedAt, e.Version);
}
