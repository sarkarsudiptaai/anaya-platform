using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Deactivates an ACTIVE customer. Deactivation replaces deletion for
/// customers with history: an inactive customer keeps its loyalty account
/// and addresses, but no points can be earned or redeemed for it (the points
/// handlers reject INACTIVE customers). No outbox event: deactivation is
/// admin bookkeeping.
/// </summary>
public sealed record DeactivateCustomerCommand(Guid CustomerId) : ICommand<CustomerResponse>;

public sealed class DeactivateCustomerCommandValidator : AbstractValidator<DeactivateCustomerCommand>
{
    public DeactivateCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public sealed class DeactivateCustomerCommandHandler
    : IRequestHandler<DeactivateCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public DeactivateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<CustomerResponse>> Handle(DeactivateCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var deactivated = customer.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<CustomerResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
