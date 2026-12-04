using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Full replace of a customer's editable fields (PUT semantics). Code is
/// the business key and is never changed here. Status is changed only
/// through Activate/Deactivate.
/// </summary>
public sealed record UpdateCustomerCommand(Guid CustomerId, UpdateCustomerRequest Request)
    : ICommand<CustomerResponse>;

public sealed class UpdateCustomerCommandValidator : AbstractValidator<UpdateCustomerCommand>
{
    public UpdateCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Phone).MaximumLength(32)
            .When(x => x.Request.Phone is not null);
        RuleFor(x => x.Request.Email).EmailAddress().MaximumLength(200)
            .When(x => x.Request.Email is not null);
        RuleFor(x => x.Request.IdentityKeyType).MaximumLength(32)
            .When(x => x.Request.IdentityKeyType is not null);
    }
}

public sealed class UpdateCustomerCommandHandler
    : IRequestHandler<UpdateCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public UpdateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<CustomerResponse>> Handle(UpdateCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var updated = customer.Update(cmd.Request.FullName, cmd.Request.Phone,
            cmd.Request.Email, cmd.Request.IdentityKeyType);
        if (updated.IsFailure)
        {
            return Result<CustomerResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
