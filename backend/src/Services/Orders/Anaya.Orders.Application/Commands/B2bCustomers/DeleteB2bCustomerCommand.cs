using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.B2bCustomers;

/// <summary>
/// Deletes a B2B customer. Guarded: a customer with orders or credit checks
/// still referencing them cannot be deleted (409). Blocking replaces deletion
/// for customers with history.
/// </summary>
public sealed record DeleteB2bCustomerCommand(Guid B2bCustomerId) : ICommand;

public sealed class DeleteB2bCustomerCommandValidator
    : AbstractValidator<DeleteB2bCustomerCommand>
{
    public DeleteB2bCustomerCommandValidator()
    {
        RuleFor(x => x.B2bCustomerId).NotEmpty();
    }
}

public sealed class DeleteB2bCustomerCommandHandler
    : IRequestHandler<DeleteB2bCustomerCommand, Result>
{
    private readonly IB2bCustomerRepository _customers;
    private readonly IOrderRepository _orders;
    private readonly ICreditCheckRepository _checks;
    private readonly IUnitOfWork _uow;

    public DeleteB2bCustomerCommandHandler(IB2bCustomerRepository customers,
        IOrderRepository orders, ICreditCheckRepository checks, IUnitOfWork uow)
    {
        _customers = customers;
        _orders = orders;
        _checks = checks;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteB2bCustomerCommand cmd, CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.B2bCustomerId, ct);
        if (customer is null)
        {
            return Result.Failure(Errors.NotFound("B2bCustomer"));
        }

        if (await _orders.ExistsAsync(o => o.B2bCustomerId == cmd.B2bCustomerId, ct)
            || await _checks.ExistsAsync(c => c.B2bCustomerId == cmd.B2bCustomerId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "B2B customer cannot be deleted: orders or credit checks still reference them."));
        }

        _customers.Remove(customer);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
