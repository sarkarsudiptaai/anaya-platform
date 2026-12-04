using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record CreateCustomerRequest(string Code, string FullName, string? Phone,
    string? Email, string? IdentityKeyType);

public sealed record UpdateCustomerRequest(string FullName, string? Phone, string? Email,
    string? IdentityKeyType);

public sealed record CustomerResponse(Guid Id, string Code, string FullName, string? Phone,
    string? Email, string IdentityKeyType, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static CustomerResponse From(Domain.Customer e) => new(e.Id, e.Code, e.FullName,
        e.Phone, e.Email, e.IdentityKeyType, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
