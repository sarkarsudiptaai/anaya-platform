using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>Re-activates an INACTIVE customer. No outbox event: activation is admin bookkeeping.</summary>
public sealed record ActivateCustomerCommand(Guid CustomerId) : ICommand<CustomerResponse>;

public sealed class ActivateCustomerCommandValidator : AbstractValidator<ActivateCustomerCommand>
{
    public ActivateCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public sealed class ActivateCustomerCommandHandler
    : IRequestHandler<ActivateCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public ActivateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<CustomerResponse>> Handle(ActivateCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var activated = customer.Activate();
        if (activated.IsFailure)
        {
            return Result<CustomerResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
