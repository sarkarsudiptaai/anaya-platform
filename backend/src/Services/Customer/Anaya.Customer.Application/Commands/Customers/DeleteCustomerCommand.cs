using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Deletes a customer. Guarded 409 when the customer is in use: a customer
/// with a loyalty account or any address cannot be deleted, because the DDL
/// foreign keys would reject it — the guard turns that into a clean conflict
/// instead of a 500. Deactivation is the normal way to retire a customer
/// with history; deletion is only for a customer that never got going.
/// </summary>
public sealed record DeleteCustomerCommand(Guid CustomerId) : ICommand;

public sealed class DeleteCustomerCommandValidator : AbstractValidator<DeleteCustomerCommand>
{
    public DeleteCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public sealed class DeleteCustomerCommandHandler
    : IRequestHandler<DeleteCustomerCommand, Result>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICustomerAddressRepository _addresses;
    private readonly IUnitOfWork _uow;

    public DeleteCustomerCommandHandler(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, ICustomerAddressRepository addresses,
        IUnitOfWork uow)
    {
        _customers = customers;
        _accounts = accounts;
        _addresses = addresses;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteCustomerCommand cmd, CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result.Failure(Errors.NotFound("Customer"));
        }

        if (await _accounts.ExistsAsync(a => a.CustomerId == cmd.CustomerId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Customer cannot be deleted: a loyalty account exists for it."));
        }

        if (await _addresses.ExistsAsync(a => a.CustomerId == cmd.CustomerId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Customer cannot be deleted: addresses exist for it."));
        }

        _customers.Remove(customer);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
