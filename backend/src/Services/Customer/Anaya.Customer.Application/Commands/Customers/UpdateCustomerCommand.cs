using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Full replace of a customer's editable fields (PUT semantics). Code is
/// never changed. Phone is the identity key (D-3): it re-normalises and
/// uniqueness is re-checked — taking another customer's number is a 409
/// carrying that customer's id.
/// </summary>
public sealed record UpdateCustomerCommand(Guid CustomerId, UpdateCustomerRequest Request)
    : ICommand<CustomerResponse>;

public sealed class UpdateCustomerCommandValidator : AbstractValidator<UpdateCustomerCommand>
{
    public UpdateCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Phone).NotEmpty().MaximumLength(32);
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
    private readonly CustomerIdentityOptions _identity;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public UpdateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow,
        CustomerIdentityOptions identity, IOutboxWriter? outbox = null,
        ITenantProvider? tenant = null)
    {
        _customers = customers;
        _uow = uow;
        _identity = identity;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CustomerResponse>> Handle(UpdateCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var normalised = Domain.PhoneNumber.Normalize(cmd.Request.Phone,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Result<CustomerResponse>.Failure(normalised.Error!);
        }

        var byPhone = await _customers.GetByPhoneAsync(normalised.Value!, ct);
        if (byPhone is not null && byPhone.Id != customer.Id)
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Phone {Domain.PhoneNumber.Mask(normalised.Value)} already belongs " +
                $"to customer {byPhone.Id}."));
        }

        var updated = customer.Update(cmd.Request.FullName, cmd.Request.Phone,
            cmd.Request.Email, cmd.Request.IdentityKeyType,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (updated.IsFailure)
        {
            return Result<CustomerResponse>.Failure(updated.Error!);
        }

        if (_outbox is not null && _tenant is not null)
        {
            await _outbox.AddAsync("Customer", customer.Id,
                nameof(CustomerUpdated),
                new CustomerUpdated(_tenant.TenantId, customer.Id, customer.Code,
                    customer.FullName, customer.Status, DateTimeOffset.UtcNow,
                    customer.Phone, customer.MarketingConsent), ct);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                "Phone already belongs to another customer."));
        }

        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
