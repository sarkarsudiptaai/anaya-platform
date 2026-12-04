using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.CustomerAddresses;

/// <summary>
/// Adds a saved address for a customer. The customer must exist. The
/// address is stored as the raw JSON document in the jsonb column — this
/// service does not define the document's shape. If the new address is the
/// default, the customer's other addresses stop being the default in the
/// same unit of work, so there is exactly one default per customer.
/// </summary>
public sealed record CreateCustomerAddressCommand(CreateCustomerAddressRequest Request)
    : ICommand<CustomerAddressResponse>;

public sealed class CreateCustomerAddressCommandValidator
    : AbstractValidator<CreateCustomerAddressCommand>
{
    public CreateCustomerAddressCommandValidator()
    {
        RuleFor(x => x.Request.CustomerId).NotEmpty();
        RuleFor(x => x.Request.AddressType).Must(s => s is Domain.CustomerAddress.Home
                or Domain.CustomerAddress.Work or Domain.CustomerAddress.Other)
            .WithMessage("AddressType must be HOME, WORK or OTHER.");
        RuleFor(x => x.Request.Address).NotEmpty();
    }
}

public sealed class CreateCustomerAddressCommandHandler
    : IRequestHandler<CreateCustomerAddressCommand, Result<CustomerAddressResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ICustomerAddressRepository _addresses;
    private readonly IUnitOfWork _uow;

    public CreateCustomerAddressCommandHandler(ICustomerRepository customers,
        ICustomerAddressRepository addresses, IUnitOfWork uow)
    {
        _customers = customers;
        _addresses = addresses;
        _uow = uow;
    }

    public async Task<Result<CustomerAddressResponse>> Handle(CreateCustomerAddressCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (!await _customers.ExistsAsync(c => c.Id == request.CustomerId, ct))
        {
            return Result<CustomerAddressResponse>.Failure(Errors.NotFound("Customer"));
        }

        var created = Domain.CustomerAddress.Create(request.CustomerId, request.AddressType,
            request.Address, request.IsDefault);
        if (created.IsFailure)
        {
            return Result<CustomerAddressResponse>.Failure(created.Error!);
        }

        var address = created.Value!;
        if (address.IsDefault)
        {
            await ClearOtherDefaultsAsync(request.CustomerId, address.Id, ct);
        }

        _addresses.Add(address);
        await _uow.SaveChangesAsync(ct);
        return Result<CustomerAddressResponse>.Success(CustomerAddressResponse.From(address));
    }

    private async Task ClearOtherDefaultsAsync(Guid customerId, Guid exceptId,
        CancellationToken ct)
    {
        var others = await _addresses.ListAsync(
            a => a.CustomerId == customerId && a.Id != exceptId && a.IsDefault,
            new PaginationParams(1, 500), ct);
        foreach (var other in others.Items)
        {
            other.SetDefault(false);
        }
    }
}
