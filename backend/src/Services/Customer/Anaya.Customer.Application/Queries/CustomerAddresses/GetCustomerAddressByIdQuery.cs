using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.CustomerAddresses;

public sealed record GetCustomerAddressByIdQuery(Guid CustomerAddressId)
    : IQuery<CustomerAddressResponse>;

public sealed class GetCustomerAddressByIdQueryValidator
    : AbstractValidator<GetCustomerAddressByIdQuery>
{
    public GetCustomerAddressByIdQueryValidator()
    {
        RuleFor(x => x.CustomerAddressId).NotEmpty();
    }
}

public sealed class GetCustomerAddressByIdQueryHandler
    : IRequestHandler<GetCustomerAddressByIdQuery, Result<CustomerAddressResponse>>
{
    private readonly ICustomerAddressRepository _addresses;

    public GetCustomerAddressByIdQueryHandler(ICustomerAddressRepository addresses)
    {
        _addresses = addresses;
    }

    public async Task<Result<CustomerAddressResponse>> Handle(GetCustomerAddressByIdQuery query,
        CancellationToken ct)
    {
        var address = await _addresses.GetByIdAsync(query.CustomerAddressId, ct);
        if (address is null)
        {
            return Result<CustomerAddressResponse>.Failure(Errors.NotFound("CustomerAddress"));
        }

        return Result<CustomerAddressResponse>.Success(CustomerAddressResponse.From(address));
    }
}
