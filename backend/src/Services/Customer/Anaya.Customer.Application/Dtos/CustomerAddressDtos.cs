using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record CreateCustomerAddressRequest(Guid CustomerId, string AddressType,
    string Address, bool IsDefault);

public sealed record UpdateCustomerAddressRequest(string AddressType, string Address,
    bool IsDefault);

public sealed record CustomerAddressResponse(Guid Id, Guid CustomerId, string AddressType,
    string Address, bool IsDefault,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static CustomerAddressResponse From(CustomerAddress e) => new(e.Id, e.CustomerId,
        e.AddressType, e.Address, e.IsDefault, e.CreatedAt, e.UpdatedAt, e.Version);
}
