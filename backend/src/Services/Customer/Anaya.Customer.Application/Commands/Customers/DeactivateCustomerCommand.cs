using Anaya.Shared.Contracts;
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
/// handlers reject INACTIVE customers). Emits CustomerUpdated for the device pack (Slice 10 Part B).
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
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public DeactivateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null)
    {
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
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

        if (_outbox is not null && _tenant is not null)
        {
            // Slice 10 Part B: status feeds the device pack (inactive
            // customers cannot take redeem/credit offline).
            await _outbox.AddAsync("Customer", customer.Id,
                nameof(CustomerUpdated),
                new CustomerUpdated(_tenant.TenantId, customer.Id, customer.Code,
                    customer.FullName, customer.Status, DateTimeOffset.UtcNow,
                    customer.Phone, customer.MarketingConsent), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
