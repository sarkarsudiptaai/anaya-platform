using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.CustomerAddresses;

/// <summary>Deletes a saved address. No guard: addresses carry no history of their own.</summary>
public sealed record DeleteCustomerAddressCommand(Guid CustomerAddressId) : ICommand;

public sealed class DeleteCustomerAddressCommandValidator
    : AbstractValidator<DeleteCustomerAddressCommand>
{
    public DeleteCustomerAddressCommandValidator()
    {
        RuleFor(x => x.CustomerAddressId).NotEmpty();
    }
}

public sealed class DeleteCustomerAddressCommandHandler
    : IRequestHandler<DeleteCustomerAddressCommand, Result>
{
    private readonly ICustomerAddressRepository _addresses;
    private readonly IUnitOfWork _uow;

    public DeleteCustomerAddressCommandHandler(ICustomerAddressRepository addresses,
        IUnitOfWork uow)
    {
        _addresses = addresses;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteCustomerAddressCommand cmd, CancellationToken ct)
    {
        var address = await _addresses.GetByIdAsync(cmd.CustomerAddressId, ct);
        if (address is null)
        {
            return Result.Failure(Errors.NotFound("CustomerAddress"));
        }

        _addresses.Remove(address);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
