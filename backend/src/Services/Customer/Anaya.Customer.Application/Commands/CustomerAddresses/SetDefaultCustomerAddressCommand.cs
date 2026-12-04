using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.CustomerAddresses;

/// <summary>
/// Marks one address as the customer's default, clearing the default flag
/// on the customer's other addresses in the same unit of work.
/// </summary>
public sealed record SetDefaultCustomerAddressCommand(Guid CustomerAddressId)
    : ICommand<CustomerAddressResponse>;

public sealed class SetDefaultCustomerAddressCommandValidator
    : AbstractValidator<SetDefaultCustomerAddressCommand>
{
    public SetDefaultCustomerAddressCommandValidator()
    {
        RuleFor(x => x.CustomerAddressId).NotEmpty();
    }
}

public sealed class SetDefaultCustomerAddressCommandHandler
    : IRequestHandler<SetDefaultCustomerAddressCommand, Result<CustomerAddressResponse>>
{
    private readonly ICustomerAddressRepository _addresses;
    private readonly IUnitOfWork _uow;

    public SetDefaultCustomerAddressCommandHandler(ICustomerAddressRepository addresses,
        IUnitOfWork uow)
    {
        _addresses = addresses;
        _uow = uow;
    }

    public async Task<Result<CustomerAddressResponse>> Handle(SetDefaultCustomerAddressCommand cmd,
        CancellationToken ct)
    {
        var address = await _addresses.GetByIdAsync(cmd.CustomerAddressId, ct);
        if (address is null)
        {
            return Result<CustomerAddressResponse>.Failure(Errors.NotFound("CustomerAddress"));
        }

        var others = await _addresses.ListAsync(
            a => a.CustomerId == address.CustomerId && a.Id != address.Id && a.IsDefault,
            new PaginationParams(1, 500), ct);
        foreach (var other in others.Items)
        {
            other.SetDefault(false);
        }

        address.SetDefault(true);
        await _uow.SaveChangesAsync(ct);
        return Result<CustomerAddressResponse>.Success(CustomerAddressResponse.From(address));
    }
}
