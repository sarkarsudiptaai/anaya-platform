using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.CustomerAddresses;

/// <summary>
/// Full replace of an address (PUT semantics). If the updated address is
/// the default, the customer's other addresses stop being the default in
/// the same unit of work.
/// </summary>
public sealed record UpdateCustomerAddressCommand(Guid CustomerAddressId,
    UpdateCustomerAddressRequest Request) : ICommand<CustomerAddressResponse>;

public sealed class UpdateCustomerAddressCommandValidator
    : AbstractValidator<UpdateCustomerAddressCommand>
{
    public UpdateCustomerAddressCommandValidator()
    {
        RuleFor(x => x.CustomerAddressId).NotEmpty();
        RuleFor(x => x.Request.AddressType).Must(s => s is Domain.CustomerAddress.Home
                or Domain.CustomerAddress.Work or Domain.CustomerAddress.Other)
            .WithMessage("AddressType must be HOME, WORK or OTHER.");
        RuleFor(x => x.Request.Address).NotEmpty();
    }
}

public sealed class UpdateCustomerAddressCommandHandler
    : IRequestHandler<UpdateCustomerAddressCommand, Result<CustomerAddressResponse>>
{
    private readonly ICustomerAddressRepository _addresses;
    private readonly IUnitOfWork _uow;

    public UpdateCustomerAddressCommandHandler(ICustomerAddressRepository addresses,
        IUnitOfWork uow)
    {
        _addresses = addresses;
        _uow = uow;
    }

    public async Task<Result<CustomerAddressResponse>> Handle(UpdateCustomerAddressCommand cmd,
        CancellationToken ct)
    {
        var address = await _addresses.GetByIdAsync(cmd.CustomerAddressId, ct);
        if (address is null)
        {
            return Result<CustomerAddressResponse>.Failure(Errors.NotFound("CustomerAddress"));
        }

        var updated = address.Update(cmd.Request.AddressType, cmd.Request.Address,
            cmd.Request.IsDefault);
        if (updated.IsFailure)
        {
            return Result<CustomerAddressResponse>.Failure(updated.Error!);
        }

        if (address.IsDefault)
        {
            var others = await _addresses.ListAsync(
                a => a.CustomerId == address.CustomerId && a.Id != address.Id && a.IsDefault,
                new PaginationParams(1, 500), ct);
            foreach (var other in others.Items)
            {
                other.SetDefault(false);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CustomerAddressResponse>.Success(CustomerAddressResponse.From(address));
    }
}
