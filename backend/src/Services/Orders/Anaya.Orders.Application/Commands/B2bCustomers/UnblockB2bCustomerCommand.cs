using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.B2bCustomers;

/// <summary>Unblocks a B2B customer (BLOCKED → ACTIVE). The customer's orders still need a fresh APPROVED credit check before they can be confirmed.</summary>
public sealed record UnblockB2bCustomerCommand(Guid B2bCustomerId)
    : ICommand<B2bCustomerResponse>;

public sealed class UnblockB2bCustomerCommandValidator
    : AbstractValidator<UnblockB2bCustomerCommand>
{
    public UnblockB2bCustomerCommandValidator()
    {
        RuleFor(x => x.B2bCustomerId).NotEmpty();
    }
}

public sealed class UnblockB2bCustomerCommandHandler
    : IRequestHandler<UnblockB2bCustomerCommand, Result<B2bCustomerResponse>>
{
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public UnblockB2bCustomerCommandHandler(IB2bCustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<B2bCustomerResponse>> Handle(UnblockB2bCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.B2bCustomerId, ct);
        if (customer is null)
        {
            return Result<B2bCustomerResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        var unblocked = customer.Unblock();
        if (unblocked.IsFailure)
        {
            return Result<B2bCustomerResponse>.Failure(unblocked.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<B2bCustomerResponse>.Success(B2bCustomerResponse.From(customer));
    }
}
